FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/DealDrop.Domain/DealDrop.Domain.csproj src/DealDrop.Domain/
COPY src/DealDrop.Application/DealDrop.Application.csproj src/DealDrop.Application/
COPY src/DealDrop.Infrastructure/DealDrop.Infrastructure.csproj src/DealDrop.Infrastructure/
COPY src/DealDrop.Api/DealDrop.Api.csproj src/DealDrop.Api/
RUN dotnet restore src/DealDrop.Api/DealDrop.Api.csproj

COPY src/DealDrop.Domain/ src/DealDrop.Domain/
COPY src/DealDrop.Application/ src/DealDrop.Application/
COPY src/DealDrop.Infrastructure/ src/DealDrop.Infrastructure/
COPY src/DealDrop.Api/ src/DealDrop.Api/
RUN dotnet publish src/DealDrop.Api/DealDrop.Api.csproj -c Release --no-restore -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && install -d -m 0700 -o "$APP_UID" /var/lib/dealdrop/data-protection
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DealDrop.Api.dll"]
