#include "events.h"

#include <windows.h>

#include <algorithm>
#include <mutex>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace events {
namespace {

constexpr size_t kMaxQueuedEvents = 1024;
constexpr size_t kMaxQueuedBytes = 4u * 1024u * 1024u;

struct Subscription {
    uint64_t token;
    vise_handle_t handle;
    std::string name;
    vise_event_fn fn;
    void *user;
};

struct Queued {
    uint64_t token;
    std::string name;
    std::string payload;
};

const vise_host_api_v1 *g_host = nullptr;
vise_host_api_v1 g_table{};
vise_handle_t g_tick{};

std::mutex g_mutex; // guards everything below; never held across a call out
std::vector<Subscription> g_subscriptions;
std::vector<Queued> g_queue;
size_t g_queued_bytes = 0;
bool g_drop_logged = false;
// Never reset: VISE's user pointer is a token, so a late callback finds nothing.
uint64_t g_next_token = 0;
// Thread and stack of the last tick. A fiber has its own stack base in the TIB.
DWORD g_tick_thread = 0;
const void *g_tick_stack = nullptr;

// Static text only: this runs when memory may be exhausted.
void log(vise_log_level_t level, std::string_view message) noexcept
{
    g_host->log(g_host->ctx, level, {message.data(), message.size()});
}

const void *stack_base() noexcept
{
    return reinterpret_cast<const NT_TIB *>(NtCurrentTeb())->StackBase;
}

auto find_token(uint64_t token) noexcept
{
    return std::find_if(g_subscriptions.begin(), g_subscriptions.end(),
                        [token](const Subscription &s) { return s.token == token; });
}

// Runs on whatever stack VISE emits from, possibly a script fiber.
void VISE_CALL on_event(void *user, vise_str_view_t name, vise_str_view_t payload) noexcept
{
    const uint64_t token = reinterpret_cast<uintptr_t>(user);
    vise_event_fn fn = nullptr;
    void *fn_user = nullptr;
    const char *dropped = nullptr;
    try {
        std::scoped_lock lock(g_mutex);
        const auto found = find_token(token);
        if (found == g_subscriptions.end())
            return;
        if (g_tick_thread == GetCurrentThreadId() && g_tick_stack == stack_base()) {
            fn = found->fn;
            fn_user = found->user;
        } else if (g_queue.size() >= kMaxQueuedEvents ||
                   g_queued_bytes + name.len + payload.len > kMaxQueuedBytes) {
            if (!std::exchange(g_drop_logged, true))
                dropped = "vise-dotnet: deferred event queue full, dropping events";
        } else {
            g_queue.push_back({token, std::string(name.data, name.len),
                               payload.len ? std::string(payload.data, payload.len) : std::string()});
            g_queued_bytes += name.len + payload.len;
        }
    } catch (...) {
        dropped = "vise-dotnet: out of memory, event dropped";
    }
    if (dropped)
        log(VISE_LOG_WARN, dropped);
    if (fn)
        fn(fn_user, name, payload);
}

void VISE_CALL on_tick(void *, double) noexcept
{
    std::vector<Queued> batch;
    try {
        std::scoped_lock lock(g_mutex);
        g_tick_thread = GetCurrentThreadId();
        g_tick_stack = stack_base();
        batch.swap(g_queue);
        g_queued_bytes = 0;
        g_drop_logged = false;
    } catch (...) {
        return;
    }

    for (const Queued &event : batch) {
        vise_event_fn fn = nullptr;
        void *fn_user = nullptr;
        try {
            // Looked up per event: a callback may unsubscribe.
            std::scoped_lock lock(g_mutex);
            const auto found = find_token(event.token);
            if (found != g_subscriptions.end()) {
                fn = found->fn;
                fn_user = found->user;
            }
        } catch (...) {
        }
        if (fn)
            fn(fn_user, {event.name.data(), event.name.size()},
               {event.payload.empty() ? nullptr : event.payload.data(), event.payload.size()});
    }
}

vise_status_t VISE_CALL subscribe(void *ctx, vise_str_view_t name, vise_event_fn fn, void *user,
                                  vise_handle_t *out_handle) noexcept
{
    if (!fn || !out_handle || !name.data || name.len == 0 || name.len > VISE_EVENT_MAX_NAME_BYTES)
        return VISE_ERR_INVALID_ARG;

    uint64_t token = 0;
    try {
        std::string copy(name.data, name.len);
        std::scoped_lock lock(g_mutex);
        // VISE sees a unique user pointer per call, so reject duplicates here.
        for (const Subscription &s : g_subscriptions)
            if (s.fn == fn && s.user == user && s.name == copy)
                return VISE_ERR_ALREADY_REGISTERED;
        token = ++g_next_token;
        g_subscriptions.push_back({token, {}, std::move(copy), fn, user});
    } catch (...) {
        return VISE_ERR_OUT_OF_MEMORY;
    }

    vise_handle_t handle{};
    const vise_status_t status = g_host->subscribe_event(
        ctx, name, &on_event, reinterpret_cast<void *>(static_cast<uintptr_t>(token)), &handle);
    try {
        std::scoped_lock lock(g_mutex);
        const auto found = find_token(token);
        if (found != g_subscriptions.end()) {
            if (status == VISE_OK)
                found->handle = handle;
            else
                g_subscriptions.erase(found);
        }
    } catch (...) {
        return VISE_ERR_INTERNAL;
    }
    if (status == VISE_OK)
        *out_handle = handle;
    return status;
}

vise_status_t VISE_CALL unsubscribe(void *ctx, vise_handle_t handle) noexcept
{
    const vise_status_t status = g_host->unsubscribe_event(ctx, handle);
    if (status != VISE_OK)
        return status;
    try {
        std::scoped_lock lock(g_mutex);
        std::erase_if(g_subscriptions, [handle](const Subscription &s) {
            return s.handle.id == handle.id && s.handle.generation == handle.generation;
        });
    } catch (...) {
        return VISE_ERR_INTERNAL;
    }
    return VISE_OK;
}

// Forgets everything about an earlier session and returns its subscriptions.
std::vector<Subscription> reset() noexcept
{
    std::vector<Subscription> old;
    g_tick = {};
    try {
        std::scoped_lock lock(g_mutex);
        old.swap(g_subscriptions);
        g_queue.clear();
        g_queued_bytes = 0;
        g_drop_logged = false;
        g_tick_thread = 0;
        g_tick_stack = nullptr;
    } catch (...) {
    }
    return old;
}

} // namespace

vise_status_t attach(const vise_host_api_v1 *host)
{
    // VISE quarantine drops our registrations without calling shutdown, so the
    // last session may still be here. Its handles are dead: do not release them.
    reset();
    g_host = host;
    // Only the part we know. A newer host's extra slots could let VISE call
    // managed code without passing through here.
    g_table = *host;
    g_table.size = sizeof(g_table);
    // Never more than the host offers, nor more than this header knows.
    g_table.abi_minor = std::min<uint16_t>(host->abi_minor, VISE_ABI_MINOR);
    if (host->subscribe_event && host->unsubscribe_event) {
        g_table.subscribe_event = &subscribe;
        g_table.unsubscribe_event = &unsubscribe;
    }
    return host->register_tick(host->ctx, &on_tick, nullptr, &g_tick);
}

const vise_host_api_v1 *table() noexcept
{
    return &g_table;
}

void detach() noexcept
{
    if (!g_host)
        return;
    if (vise_handle_valid(g_tick))
        g_host->unregister_tick(g_host->ctx, g_tick);
    const std::vector<Subscription> leftover = reset();
    for (const Subscription &s : leftover)
        if (vise_handle_valid(s.handle) && g_host->unsubscribe_event)
            g_host->unsubscribe_event(g_host->ctx, s.handle);
}

} // namespace events
