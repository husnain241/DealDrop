FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/DealDrop.PaymentMock/DealDrop.PaymentMock.csproj src/DealDrop.PaymentMock/
RUN dotnet restore src/DealDrop.PaymentMock/DealDrop.PaymentMock.csproj

COPY src/DealDrop.PaymentMock/ src/DealDrop.PaymentMock/
RUN dotnet publish src/DealDrop.PaymentMock/DealDrop.PaymentMock.csproj -c Release --no-restore -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DealDrop.PaymentMock.dll"]
