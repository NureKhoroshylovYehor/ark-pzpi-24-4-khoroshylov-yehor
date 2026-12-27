#include "thermal.hpp"
#include <climits>
#include <cstdlib>
#include <cerrno>

namespace thermal {
string Device::status() const {
    return "id=" + std::to_string(requested ? requested : job.id) +
           " state=" + (requested ? "checking" : reason) +
           " seq=" + std::to_string(last.seq) + " q=" + std::to_string(queue.size()) +
           " contact=" + (result.contact.empty() ? "-" : result.contact) +
           " warn=" + warning + " flags=" + std::to_string(last.flags) +
           " tx=" + (!retry.blocked.empty() ? retry.blocked :
                    retry.failures ? "retry" : queue.size() ? "pending" : "clear");
}

string Device::command(const string& text, bool ble, bool allowed) {
    if (ble && (!allowed || cfg.mode != "dual")) return "denied";
    if (text == "STATUS") return status();
    if (text == "STOP") {
        if (requested) { requested = 0; return "cancelled"; }
        if (!running) return "idle";
        running = false;
        reason = "stopped";
        return reason;
    }
    if (text.compare(0, 6, "START ") == 0) {
        if (text.size() <= 6 || text.find_first_not_of("0123456789", 6) != string::npos)
            return "bad_id";
        errno = 0;
        long id = std::strtol(text.c_str() + 6, nullptr, 10);
        if (errno || id < 1 || id > INT_MAX) return "bad_id";
        if (job.id == id) return running ? "already_running" : "already_done";
        if (busy()) return "busy";
        auto error = cfg.validate(model);
        if (!error.empty()) return "invalid_" + error;
        requested = (int)id;
        return "checking";
    }
    if (ble) return "denied";
    if (text == "SHOW") return cfg.encode();
    if (text == "CHECK") {
        auto err = cfg.validate(model);
        return err.empty() ? "ok" : "invalid_" + err;
    }
    if (text == "RESUME" && queue.size()) {
        retry = Retry{};
        return "retry";
    }
    if (busy()) return "busy";
    if (text == "RESET YES") {
        cfg = Settings{};
        return "reset";
    }
    if (text == "RESET") return "confirm_RESET_YES";
    return cfg.edit(text) ? "updated" : "invalid_command";
}

string Device::activate(const Reply& reply, bool sensorsReady) {
    int id = requested;
    requested = 0;
    if (!id || running || queue.size()) return "cancelled";
    if (reply.status == 404) return "no_job";
    if (reply.status != 200) return "http_" + std::to_string(reply.status);
    Job plan;
    if (!parseJob(reply.body, plan)) return "bad_job";
    if (id != plan.id || !plan.matches(cfg, model)) return "mismatch";
    if (!sensorsReady) return "sensors";
    job = plan;
    analysis = Analysis{};
    last = Point{};
    result = Result{};
    warning = '-';
    retry = Retry{};
    running = true;
    reason = "running";
    return "started";
}

bool Device::record(int ms, Triple t) {
    if (!running) return false;
    if ((!last.seq && ms != 0) || (last.seq && ms <= last.ms)) {
        running = false;
        reason = "clock_error";
        return false;
    }
    Point next = sample(last.seq + 1, ms, t);
    if (!queue.append(job.id, next)) {
        running = false;
        reason = "queue_full";
        return false;
    }
    last = next;
    result = analysis.evaluate(last, job, cfg);
    if (result.warning != '-') warning = result.warning;
    if (last.seq == job.count) {
        running = false;
        reason = "complete";
    }
    return true;
}

bool Device::receive(int series, const Reply& reply, uint32_t now) {
    if (series != job.id || !queue.size()) return false;
    if (reply.status == 200 && queue.confirm(series, reply.body)) {
        retry = Retry{};
        return true;
    }
    retry.fail(cfg, now, reply);
    return false;
}
} // namespace thermal
