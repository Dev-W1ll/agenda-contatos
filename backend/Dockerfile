FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Agenda.Api/Agenda.Api.csproj src/Agenda.Api/
RUN dotnet restore src/Agenda.Api/Agenda.Api.csproj
COPY src/Agenda.Api/ src/Agenda.Api/
RUN dotnet publish src/Agenda.Api/Agenda.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .

# Banco SQLite num volume (/data) para sobreviver a recriações do container.
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID

ENV ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__Default="Data Source=/data/agenda.db"
EXPOSE 8080
ENTRYPOINT ["dotnet", "Agenda.Api.dll"]
