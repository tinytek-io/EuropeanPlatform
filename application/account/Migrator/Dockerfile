FROM mcr.microsoft.com/dotnet/runtime:11.0.0-resolute-chiseled-extra

WORKDIR /app
COPY ./Migrator/publish .

USER app

ENTRYPOINT ["dotnet", "Account.Migrator.dll"]
