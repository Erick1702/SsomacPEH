FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Ssomac.Backoffice -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# fontconfig y fuentes: las usa la generación de PDF; tzdata: la zona America/Lima de Hangfire
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl tzdata fontconfig fonts-dejavu-core \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "Ssomac.Backoffice.dll"]