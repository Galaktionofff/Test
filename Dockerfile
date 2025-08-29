# Используем официальный образ для запуска
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
WORKDIR /app
EXPOSE 80
EXPOSE 443

RUN apt-get update && \
    apt-get install -y tzdata && \
    ln -sf /usr/share/zoneinfo/Asia/Yekaterinburg /etc/localtime && \
    echo "Asia/Yekaterinburg" > /etc/timezone

ENV ASPNETCORE_URLS=http://+:80
ENV TZ=Asia/Yekaterinburg

# Используем образ SDK для сборки
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Копируем файл проекта и восстанавливаем зависимости
COPY ["Project.csproj", "."]
RUN dotnet restore "./Project.csproj"

# Копируем весь код и собираем
COPY . .
WORKDIR "/src/."
RUN dotnet build "Project.csproj" -c Release -o /app/build

# Публикуем приложение
FROM build AS publish
RUN dotnet publish "Project.csproj" -c Release -o /app/publish

# Финальный образ
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .

COPY Import ./Import/

RUN mkdir -p /app/keys && chmod 755 /app/keys

# Важно! Переменные окружения задаются при запуске контейнера, не здесь
ENTRYPOINT ["dotnet", "Project.dll"]