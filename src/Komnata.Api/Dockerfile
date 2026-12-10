# Этап 1: сборка и публикация приложения.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Сначала только файлы проектов и общие props — чтобы слой restore кэшировался отдельно от исходников.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Komnata.Domain/Komnata.Domain.csproj src/Komnata.Domain/
COPY src/Komnata.Infrastructure/Komnata.Infrastructure.csproj src/Komnata.Infrastructure/
COPY src/Komnata.Api/Komnata.Api.csproj src/Komnata.Api/
# Платформа указана при restore и publish: иначе в образ попадают нативные библиотеки
# SkiaSharp сразу для всех процессорных архитектур и он распухает в несколько раз.
RUN dotnet restore src/Komnata.Api/Komnata.Api.csproj -r linux-x64

COPY src/ src/
RUN dotnet publish src/Komnata.Api/Komnata.Api.csproj -c Release -r linux-x64 --self-contained false -o /app/publish --no-restore /p:UseAppHost=false

# Этап 2: итоговый образ.
# Не Alpine: нативная библиотека SkiaSharp собрана для glibc. Собственные зависимости она несёт с собой.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
# Порту 8080 приложение слушает по умолчанию (переменная образа HTTP_PORTS).
EXPOSE 8080

# Библиотека Kerberos, которую провайдер PostgreSQL пытается загрузить при старте.
# Без неё в лог пишется сообщение об ошибке загрузки, хотя парольная аутентификация работает.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

# Не root: в образах .NET 8+ для этого предопределена переменная APP_USER.
USER $APP_USER
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Komnata.Api.dll"]
