# SplitwiseClone

Веб-API на ASP.NET Core (.NET 10) для обліку спільних витрат у групах та підрахунку балансів.

## Живий Swagger
https://splitwiseclone-vika-ist-31.onrender.com/swagger/index.html

(На безкоштовному Render перший запит може вантажитись ~30-50 секунд, поки сервер прокинеться).

## Стек
- C# / .NET 10, Entity Framework Core, PostgreSQL (Neon)
- FluentValidation, ProblemDetails для обробки помилок
- Авторизація та перевірка доступу до груп
- xUnit + Moq (52 тести)
- Docker, GitHub Actions, деплой на Render

## Як запустити локально

1. Склонувати репозиторій:
   git clone https://github.com/vikausipyuk2002-spec/SplitwiseClone-Vika-IST-31-.git

2. Додати рядок підключення до БД через User Secrets (у папці SplitwiseClone-Vika-IST-31):
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "твій_рядок_підключення"

3. Запустити проєкт:
   dotnet run

## Запуск тестів
У корені репозиторію виконати:
dotnet test
