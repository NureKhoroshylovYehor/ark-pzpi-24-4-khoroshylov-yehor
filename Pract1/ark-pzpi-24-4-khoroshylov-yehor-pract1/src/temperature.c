#include "temperature.h"

#include <math.h>

static const double SENSOR_MIN_C = -50.0;
static const double SENSOR_MAX_C = 60.0;
static const double LOW_C = 18.0;
static const double HIGH_C = 26.0;

static bool outside_target(double value_c)
{
    /* Обидві межі належать цільовому інтервалу. */
    return value_c < LOW_C || value_c > HIGH_C;
}

bool summarize(const double values[], size_t count,
               struct temp_stats *out)
{
    if (values == NULL || out == NULL || count == 0 ||
        count > MAX_READINGS) {
        return false;
    }

    struct temp_stats stats = {values[0], values[0], 0, 0};
    double sum_c = 0;
    for (size_t i = 0; i < count; ++i) {
        const double value_c = values[i];
        if (!isfinite(value_c) || value_c < SENSOR_MIN_C ||
            value_c > SENSOR_MAX_C) {
            return false;
        }
        if (value_c < stats.min_c) {
            stats.min_c = value_c;
        }
        if (value_c > stats.max_c) {
            stats.max_c = value_c;
        }
        if (outside_target(value_c)) {
            ++stats.outside;
        }
        sum_c += value_c;
    }

    stats.mean_c = sum_c / (double)count;
    *out = stats;
    return true;
}
