// The host table handed to managed code. It is VISE's table with
// subscribe_event / unsubscribe_event replaced, so that no event enters .NET
// anywhere but on the tick thread's own stack (see vise_dotnet_boot.h).
#ifndef VISE_DOTNET_EVENTS_H
#define VISE_DOTNET_EVENTS_H

#include <vise.h>

namespace events {

// Copies the table and registers the native tick that delivers deferred events.
// Call before managed code runs. host must stay valid until detach returns.
vise_status_t attach(const vise_host_api_v1 *host);

const vise_host_api_v1 *table() noexcept;

// Releases the tick, leftover subscriptions and queued events.
void detach() noexcept;

} // namespace events

#endif
