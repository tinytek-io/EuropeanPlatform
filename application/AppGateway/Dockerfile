FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-resolute-chiseled

WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production
COPY ./AppGateway/publish .

USER app

ENTRYPOINT ["dotnet", "AppGateway.dll"]
