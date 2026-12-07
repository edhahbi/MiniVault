FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src/MiniVault.Protocol/MiniVault.Protocol.csproj src/MiniVault.Protocol/
COPY src/MiniVault.Cli/MiniVault.Cli.csproj src/MiniVault.Cli/
RUN dotnet restore src/MiniVault.Cli/MiniVault.Cli.csproj

COPY src/ src/
RUN dotnet publish src/MiniVault.Cli/MiniVault.Cli.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "MiniVault.Cli.dll"]
