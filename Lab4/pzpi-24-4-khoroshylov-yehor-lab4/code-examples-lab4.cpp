#include "thermal.hpp"

// Контрольний приклад входить до цілі checks.
bool controlExample() {
    using namespace thermal;
    Settings cfg;
    Job plan{1, 2000, 3, "simulated", "SIM-A,SIM-B,SIM-C", 0};
    Analysis calc;
    Outbox out;
    const Triple data[] = {{22, 22, 21}, {23, 22.5, 21}, {25, 24, 21}};
    Result last;
    for (int i = 0; i < plan.count; ++i) {
        Point p = sample(i + 1, i * plan.interval, data[i]);
        last = calc.evaluate(p, plan, cfg);
        if (!out.append(plan.id, p)) return false;
    }
    return last.d == 1 && last.h == 4 && last.k == 3 &&
           !out.packet().empty() && out.confirm(1, R"({"accepted":[1,2,3]})") &&
           out.size() == 0;
}
