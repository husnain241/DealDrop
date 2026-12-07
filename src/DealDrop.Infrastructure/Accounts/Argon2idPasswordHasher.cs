using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DealDrop.Application.Accounts;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using NSec.Cryptography;

namespace DealDrop.Infrastructure.Accounts;

public sealed class Argon2idPasswordHasher : IPasswordHasher<DealDropUser>
{
    private const int MemoryKiB = 32 * 1024;
    private const int Iterations = 2;
    private const int SaltLength = 16;
    private const int HashLength = 32;
    private static readonly Argon2id CurrentAlgorithm = CreateAlgorithm(MemoryKiB, Iterations);
    private readonly byte[] _dummySalt = RandomNumberGenerator.GetBytes(SaltLength);

    public string HashPassword(DealDropUser user, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length > AccountValidation.MaxPasswordCodeUnits)
        {
            throw new ArgumentException("Password exceeds the permitted length.", nameof(password));
        }

        Span<byte> salt = stackalloc byte[SaltLength];
        Span<byte> hash = stackalloc byte[HashLength];
        RandomNumberGenerator.Fill(salt);
        try
        {
            Derive(CurrentAlgorithm, password, salt, hash);
            return FormattableString.Invariant($"$argon2id$v=19$m={MemoryKiB},t={Iterations},p=1${Encode(salt)}${Encode(hash)}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    public PasswordVerificationResult VerifyHashedPassword(DealDropUser user, string hashedPassword, string providedPassword) =>
        Verify(hashedPassword, providedPassword, useDummyHash: false);

    internal PasswordVerificationResult VerifyForLogin(string? hashedPassword, string providedPassword) =>
        Verify(hashedPassword, providedPassword, useDummyHash: true);

    private PasswordVerificationResult Verify(string? hashedPassword, string providedPassword, bool useDummyHash)
    {
        if (providedPassword is null || providedPassword.Length > AccountValidation.MaxPasswordCodeUnits)
        {
            return PasswordVerificationResult.Failed;
        }

        Span<byte> salt = stackalloc byte[SaltLength];
        Span<byte> expected = stackalloc byte[HashLength];
        Span<byte> actual = stackalloc byte[HashLength];
        try
        {
            if (!TryDecode(hashedPassword, salt, expected, out var memory, out var iterations))
            {
                if (useDummyHash)
                {
                    Derive(CurrentAlgorithm, providedPassword, _dummySalt, actual);
                }

                return PasswordVerificationResult.Failed;
            }

            var algorithm = memory == MemoryKiB && iterations == Iterations
                ? CurrentAlgorithm
                : CreateAlgorithm(memory, iterations);
            Derive(algorithm, providedPassword, salt, actual);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                return PasswordVerificationResult.Failed;
            }

            // Upgrade older settings without replacing a hash that uses a higher cost in either dimension.
            return memory <= MemoryKiB && iterations <= Iterations && (memory < MemoryKiB || iterations < Iterations)
                ? PasswordVerificationResult.SuccessRehashNeeded
                : PasswordVerificationResult.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actual);
            CryptographicOperations.ZeroMemory(expected);
        }
    }

    private static bool TryDecode(string? value, Span<byte> salt, Span<byte> hash, out int memory, out int iterations)
    {
        memory = 0;
        iterations = 0;
        if (value is null || value.Length > 120
            || value.Split('$') is not ["", "argon2id", "v=19", var parameters, var encodedSalt, var encodedHash]
            || parameters.Split(',') is not [var memoryPart, var iterationPart, "p=1"])
        {
            return false;
        }

        return TryReadParameter(memoryPart, "m=", out memory) && memory is >= 8 and <= 64 * 1024
            && TryReadParameter(iterationPart, "t=", out iterations) && iterations is >= 1 and <= 4
            && TryDecodePart(encodedSalt, salt, 22, "==") && TryDecodePart(encodedHash, hash, 43, "=");
    }

    private static bool TryReadParameter(string part, string prefix, out int value)
    {
        value = 0;
        return part.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(part.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryDecodePart(string text, Span<byte> result, int encodedLength, string padding) =>
        text.Length == encodedLength && Convert.TryFromBase64String(text + padding, result, out var written)
        && written == result.Length && string.Equals(Encode(result), text, StringComparison.Ordinal);

    private static string Encode(ReadOnlySpan<byte> value) => Convert.ToBase64String(value).TrimEnd('=');

    private static Argon2id CreateAlgorithm(int memory, int iterations) =>
        PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            MemorySize = memory,
            NumberOfPasses = iterations,
            DegreeOfParallelism = 1
        });

    private static void Derive(Argon2id algorithm, string password, ReadOnlySpan<byte> salt, Span<byte> destination)
    {
        Span<byte> passwordBytes = stackalloc byte[Encoding.UTF8.GetByteCount(password)];
        try
        {
            Encoding.UTF8.GetBytes(password, passwordBytes);
            algorithm.DeriveBytes(passwordBytes, salt, destination);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}
