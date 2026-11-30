FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-resolute-chiseled-extra

WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production
COPY ./Api/publish .

USER app

ENTRYPOINT ["dotnet", "BackOffice.Api.dll"]
