#include "temperature.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>

static bool parse_reading(const char *text, double *value)
{
    char *end;
    errno = 0;
    *value = strtod(text, &end);
    return end != text && *end == '\0' && errno != ERANGE;
}

int main(int argc, char *argv[])
{
    if (argc < 2 || argc > MAX_READINGS + 1) {
        fputs("Вимірів немає або їх забагато.\n", stderr);
        return EXIT_FAILURE;
    }

    const size_t count = (size_t)(argc - 1);
    double values[MAX_READINGS];
    for (size_t i = 0; i < count; ++i) {
        if (!parse_reading(argv[i + 1], &values[i])) {
            fputs("Некоректне число.\n", stderr);
            return EXIT_FAILURE;
        }
    }

    struct temp_stats stats;
    if (!summarize(values, count, &stats)) {
        fputs("Недопустиме вимірювання.\n", stderr);
        return EXIT_FAILURE;
    }

    printf("Мінімум %.2f °C\n", stats.min_c);
    printf("Максимум %.2f °C\n", stats.max_c);
    printf("Середнє %.2f °C\n", stats.mean_c);
    printf("Поза діапазоном %zu\n", stats.outside);
    return EXIT_SUCCESS;
}
