#include "temperature.h"

#include <assert.h>
#include <math.h>
#include <stdio.h>

static void test_limits(void)
{
    const double edges[] = {18, 26};
    struct temp_stats stats;

    assert(summarize(edges, 2, &stats));
    assert(stats.outside == 0);
    assert(stats.mean_c == 22);
}

static void test_mixed(void)
{
    const double values[] = {16, 20, 24, 30};
    struct temp_stats stats;

    assert(summarize(values, 4, &stats));
    assert(stats.min_c == 16 && stats.max_c == 30);
    assert(stats.mean_c == 22.5 && stats.outside == 2);
}

static void test_invalid(void)
{
    const double values[] = {20, 61};
    const double missing[] = {NAN};
    struct temp_stats stats = {1, 2, 1.5, 2};

    assert(!summarize(values, 0, &stats));
    assert(!summarize(NULL, 1, &stats));
    assert(!summarize(values, 1, NULL));
    assert(!summarize(missing, 1, &stats));
    assert(!summarize(values, 2, &stats));
    assert(stats.min_c == 1 && stats.max_c == 2);
    assert(stats.mean_c == 1.5 && stats.outside == 2);
}

int main(void)
{
    test_limits();
    test_mixed();
    test_invalid();
    puts("Модульні тести пройдено.");
    return 0;
}
