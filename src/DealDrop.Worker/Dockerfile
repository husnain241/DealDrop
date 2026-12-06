FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/DealDrop.Domain/DealDrop.Domain.csproj src/DealDrop.Domain/
COPY src/DealDrop.Application/DealDrop.Application.csproj src/DealDrop.Application/
COPY src/DealDrop.Infrastructure/DealDrop.Infrastructure.csproj src/DealDrop.Infrastructure/
COPY src/DealDrop.Worker/DealDrop.Worker.csproj src/DealDrop.Worker/
RUN dotnet restore src/DealDrop.Worker/DealDrop.Worker.csproj

COPY src/DealDrop.Domain/ src/DealDrop.Domain/
COPY src/DealDrop.Application/ src/DealDrop.Application/
COPY src/DealDrop.Infrastructure/ src/DealDrop.Infrastructure/
COPY src/DealDrop.Worker/ src/DealDrop.Worker/
RUN dotnet publish src/DealDrop.Worker/DealDrop.Worker.csproj -c Release --no-restore -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0-noble
WORKDIR /app
COPY --from=build /out/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "DealDrop.Worker.dll"]
