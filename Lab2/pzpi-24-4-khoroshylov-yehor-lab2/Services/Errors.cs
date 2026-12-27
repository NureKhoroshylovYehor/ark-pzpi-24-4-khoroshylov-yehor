namespace Thermal;

public static class Errors
{
    public static object Message(HttpContext context, string code)
    {
        var pair = code switch
        {
            "http_401" => ("Потрібна автентифікація", "Authentication required"),
            "http_403" => ("Доступ заборонено", "Access denied"),
            "http_404" => ("Запис не знайдено", "Record not found"),
            "http_415" => ("Очікується JSON", "JSON expected"),
            "constraint" => ("Порушено обмеження бази", "Database constraint violated"),
            "different_value" => ("Номер уже має інші дані", "Conflicting reading"),
            "duplicate_code" => ("Код уже зайнятий", "Code already in use"),
            "not_ready" => ("Перевірте зразок, пристрій та умови запуску", "Setup not ready"),
            "unsuitable_series" => ("Серії не відповідають вимогам паспорта", "Unsuitable series"),
            "closed" => ("Запис не активний", "Recording is not active"),
            "not_closed" => ("Серію ще не закрито", "Series is still open"),
            "wrong_state" => ("Недопустимий стан серії", "Invalid state"),
            "sample_locked" => ("Картку заблоковано", "Sample locked"),
            "invalid_time" => ("Час має зростати", "Time must increase"),
            "invalid_point" => ("Перевірте номер, час, температуру та ознаки якості", "Invalid reading"),
            "invalid_packet" => ("Очікується від 1 до 120 відліків", "Expected 1 to 120 readings"),
            "invalid_impact" => ("Вплив поза межами серії", "Impact outside series"),
            "repeated_series" => ("Номер серії повторюється", "Duplicate series"),
            "server_error" => ("Помилка сервера", "Server error"),
            _ => ("Перевірте дані запиту", "Check request data")
        };
        var en = context.Request.Headers.AcceptLanguage.ToString()
            .StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return new { code, message = en ? pair.Item2 : pair.Item1 };
    }
}
