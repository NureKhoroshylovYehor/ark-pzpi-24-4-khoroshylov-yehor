/**
 * @file temperature.h
 * @brief Статистика серії температур у градусах Цельсія.
 */
#ifndef TEMPERATURE_H
#define TEMPERATURE_H

#include <stdbool.h>
#include <stddef.h>

enum { MAX_READINGS = 64 };

struct temp_stats {
    double min_c;
    double max_c;
    double mean_c;
    size_t outside;
};

/**
 * @brief Обчислює статистику й рахує виходи за межі [18, 26] °C.
 * @param[in] values Масив скінченних значень від -50 до 60 °C.
 * @param[in] count Кількість вимірів від 1 до MAX_READINGS.
 * @param[out] out Результат. У разі помилки не змінюється.
 * @return true у разі успіху, false за хибних даних або NULL.
 */
bool summarize(const double values[], size_t count,
               struct temp_stats *out);

#endif
