# Паспортизація теплових характеристик електронних матеріалів

Сервер ЛР2. ASP.NET Core Web API, SQLite, EF Core та Identity. Достатньо .NET SDK 10.0.x. Команди виконують із каталогу з Thermal.csproj. Фізична плата для перевірки не потрібна.

## Збирання й автоматична перевірка

```
dotnet restore
dotnet build --no-restore
dotnet run --project Tests
```

Клієнт запускає зібраний сервер Debug на вільному локальному порту, створює тимчасову БД, надсилає HTTP-запити та перезапускає процес. Наприкінці видаляє свою БД. Очікуваний підсумок — PASS 71.

## Локальний запуск у PowerShell

Для першого запуску створіть окремі випадкові облікові дані. Залиште це вікно відкритим. Не публікуйте значення змінних.

```powershell
function New-ThermalSecret {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    [Convert]::ToBase64String($bytes) + 'aZ7!'
}
$env:LAB_DEMO = '1'
$env:LAB_OPERATOR = New-ThermalSecret
$env:LAB_REVIEWER = New-ThermalSecret
$env:LAB_ADMIN = New-ThermalSecret
$env:LAB_KEY = New-ThermalSecret
$env:LAB_OPERATOR
$env:LAB_KEY
dotnet run --no-build --urls http://127.0.0.1:5160
```

Сервер застосовує міграції автоматично. Типовий файл — thermal.db. Інший шлях задає LAB_DB. Значення LAB_OPERATOR, LAB_REVIEWER, LAB_ADMIN відповідають логінам operator, reviewer, admin. Паролі від 12 символів мають містити велику й малу літери, цифру та спеціальний символ. LAB_KEY — випадковий ключ пристрою від 32 символів. Початкові дані містять матеріал, SIM-01 та канали A, B, C.

Збережіть секрети у власному захищеному сховищі. Повторний запуск не перезаписує наявні паролі або ключ плати. Для вже заповненої бази можна прибрати LAB_DEMO та інші секрети з оточення. Для чистого досліду задайте новий шлях LAB_DB. Без LAB_DEMO=1 нова БД матиме лише структуру.

HTTP призначений лише для локальної перевірки. Для мережі налаштуйте HTTPS у Kestrel з довіреним сертифікатом для імені вузла. Не передавайте токени через незахищену мережу. Захистіть сховище ключів ASP.NET Core Data Protection засобами ОС.

## Перевірка API

1. Відкрийте http://127.0.0.1:5160/swagger/index.html. Опис доступний за шляхом /openapi.json.
2. У POST /api/auth/login введіть логін operator і значення LAB_OPERATOR. У вікні Authorize вставте в Bearer лише accessToken. Строк дії становить 1800 с.
3. Створіть матеріал і зразок. Для серії задайте фактичні ідентифікатори, source = simulated і три цикли. Почніть запис через start.
4. Приберіть Bearer у вікні Authorize. Задайте DeviceKey зі змінної LAB_KEY. Перевірте GET /api/device/active та передайте масив у measurements.
5. Приберіть DeviceKey, поверніть Bearer. Завершіть серію через finish, перегляньте curve та protocol. За повною серією можна створити чернетку. Модельні дані залишаються позначеними simulated.
6. Файл requests.http містить послідовність запитів для REST Client у Visual Studio Code. Відкривайте редактор із середовища, у якому задано LAB_OPERATOR та LAB_KEY. Виконуйте блоки послідовно на чистій демонстраційній базі.

## Подальші зміни

Міграції зберігаються у Migrations. Для зміни моделі встановіть dotnet-ef версії 10.0.16. Після редагування створіть наступну міграцію командою dotnet ef migrations add НазваЗміни. Запуск сервера застосує її. Не замінюйте міграції викликом EnsureCreated.

Основні обмеження — одна лабораторія, невеликі серії до 10 000 циклів, лише чернетки паспортів. Адміністрування, обчислення та прошивка ESP32 належать до подальших етапів.
