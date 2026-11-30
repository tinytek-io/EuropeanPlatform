FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-resolute-chiseled-extra

WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production
COPY ./Workers/publish .

USER app

ENTRYPOINT ["dotnet", "BackOffice.Workers.dll"]
