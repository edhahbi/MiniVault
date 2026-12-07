FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src/MiniVault.Protocol/MiniVault.Protocol.csproj src/MiniVault.Protocol/
COPY src/MiniVault.StorageNode/MiniVault.StorageNode.csproj src/MiniVault.StorageNode/
RUN dotnet restore src/MiniVault.StorageNode/MiniVault.StorageNode.csproj

COPY src/ src/
RUN dotnet publish src/MiniVault.StorageNode/MiniVault.StorageNode.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
WORKDIR /app
RUN mkdir -p /data && chown $APP_UID /data
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "MiniVault.StorageNode.dll"]
