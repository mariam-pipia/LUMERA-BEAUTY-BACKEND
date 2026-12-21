# LUMÉRA BEAUTY: storefront + API in one container (for Render)
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY LumeraBackend.csproj .
RUN dotnet restore LumeraBackend.csproj
COPY . .
# Get the storefront from the make-up-web repository and put it in wwwroot
RUN git clone --depth 1 https://github.com/mariam-pipia/make-up-web /tmp/frontend \
 && rm -rf /tmp/frontend/.git /tmp/frontend/.vscode \
 && cp -r /tmp/frontend/. wwwroot/
RUN dotnet publish LumeraBackend.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
# The app writes its JSON data files, so it needs write access to /app
USER root
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "LumeraBackend.dll"]
