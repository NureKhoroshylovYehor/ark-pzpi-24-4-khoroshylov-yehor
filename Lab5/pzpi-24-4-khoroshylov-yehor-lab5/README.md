# ЛР5. Розгортання і перевірка системи паспортизації

Потрібні сусідні каталоги Lab3, Lab4 і Lab5 з цього репозиторію. Середовище — Linux або WSL, .NET SDK 10, Python 3.10+, CMake 3.18+, Make, компілятор C++17 і заголовки libcurl. Для першого збирання потрібен доступ до NuGet і ArduinoJson 7.4.2. OpenSSL потрібен для окремого тесту HTTPS із ЛР4.

З кореня репозиторію виконайте

```sh
demo=Lab5/pzpi-24-4-khoroshylov-yehor-lab5/code-examples-lab5.py
python3 "$demo" --build
python3 "$demo" --realtime
```

Перша команда Python збирає сервер і модель, запускає CTest і дослід із прискореним часом. Друга використовує зібрані файли, тримає модель у режимі OFFLINE 60 с і подає команду STEP кожні 2 с. Радіозв’язок і фізичні датчики не потрібні.

Сценарій запускає Kestrel на вільному порту 127.0.0.1 та перевіряє SIM-01, P-84, розрахунки, погодження паспорта, ролі, імпорт, повтор пакета й резервну копію. Успішне завершення позначено `PASS Lab5`. Паролі та ключ створюються на час запуску. Після зупинки сервера тимчасова тека з базами видаляється.

Окремі перевірки попередніх робіт після збирання

```sh
server="$PWD/Lab3/pzpi-24-4-khoroshylov-yehor-lab3"
client="$PWD/Lab4/pzpi-24-4-khoroshylov-yehor-lab4"
(cd "$server" && dotnet run --project Tests)
"$client/build/checks"
python3 "$client/tests/integration.py" --server "$server" --sim "$client/build/thermal-sim" --trace
```
