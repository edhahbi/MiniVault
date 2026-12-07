FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src/MiniVault.Protocol/MiniVault.Protocol.csproj src/MiniVault.Protocol/
COPY src/MiniVault.Coordinator/MiniVault.Coordinator.csproj src/MiniVault.Coordinator/
RUN dotnet restore src/MiniVault.Coordinator/MiniVault.Coordinator.csproj

COPY src/ src/
RUN dotnet publish src/MiniVault.Coordinator/MiniVault.Coordinator.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
RUN mkdir -p /data && chown $APP_UID /data
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "MiniVault.Coordinator.dll"]
