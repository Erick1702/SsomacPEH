FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG API_URL
WORKDIR /src
COPY . .
RUN test -n "$API_URL" \
 && printf '{ "ApiBaseUrl": "%s" }' "$API_URL" > src/Ssomac.Field/wwwroot/appsettings.json
RUN dotnet publish src/Ssomac.Field -c Release -o /out

FROM nginx:1.27-alpine
COPY deploy/nginx-field.conf /etc/nginx/conf.d/default.conf
COPY --from=build /out/wwwroot /usr/share/nginx/html
EXPOSE 80