# Built from the repository root by dev/cleanup-deleted-accounts.sh.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish dev/DeletedAccountCleanup/DeletedAccountCleanup.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "DeletedAccountCleanup.dll"]
