# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# global.json fica de fora: ele fixa a versão do SDK da máquina de desenvolvimento,
# e a imagem oficial do SDK pode ter outra versão 10.0.x
COPY src/ClinicaApi/ClinicaApi.csproj src/ClinicaApi/
RUN dotnet restore src/ClinicaApi/ClinicaApi.csproj
COPY src/ src/
RUN dotnet publish src/ClinicaApi -c Release -o /app --no-restore

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir -p /data && chown app:app /data
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Clinica="Data Source=/data/clinica.db"
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClinicaApi.dll"]
