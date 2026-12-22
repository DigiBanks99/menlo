# ADR-010: Production Runs on an Oracle Cloud Free-Tier Arm VM

## Status

**Accepted** - 2026-12-16

Supersedes the "home server" parts of [ADR-001](adr-001-hosting-strategy.md) and [ADR-004](adr-004-linux-deployment-host.md). It records a move that had already happened when it was written: ADR-001 and ADR-004 still described a home server.

## Context

ADR-001 put the API, PostgreSQL and the local AI on a home server, behind a Cloudflare Tunnel. ADR-004 kept that server and made it a Linux host. Production has since moved to a virtual machine on Oracle Cloud Infrastructure's Always Free tier, an Arm VM.

The reason Menlo is self-hosted was always cost: a managed cloud database, app host and AI service cost money every month for a single household. Keeping data away from the cloud for privacy was not the reason, so a VM in someone else's data centre doesn't go against it, as long as Menlo runs and controls everything on it.

## Options Considered

### 1. A home server

- **Pros**: No provider account; the hardware is in the house
- **Cons**: Electricity and hardware to buy and keep running; depends on home internet and load shedding
- **Assessment**: Costs more than a free VM and is less reliable

### 2. Managed cloud services (app hosting, a managed database, a hosted AI service)

- **Pros**: Managed backups, scaling and uptime
- **Cons**: A monthly bill for every service, far more than one household needs
- **Assessment**: Rejected on cost, as in ADR-001

### 3. An Oracle Cloud Always Free Arm VM (Selected)

- **Pros**: No monthly cost; enough Arm cores and memory for the API, PostgreSQL and a small local model; a data centre's power and network
- **Cons**: Tied to one provider's free tier and its limits; Arm only
- **Assessment**: Runs everything Menlo runs on a home server, for nothing

## Decision

Production runs on an **Oracle Cloud Infrastructure Always Free Arm VM**.

- The VM runs Linux on `arm64`. ADR-004's host prerequisites, the `menlo-deploy` self-hosted runner and the bash deploy steps apply to it unchanged.
- The API, PostgreSQL and `llama-server` all run on the VM. No third-party service holds Menlo's data: there is no managed database, storage or AI service.
- Cloudflare Tunnel still carries requests to the VM, so it has no inbound ports open for Menlo.
- Data at rest is protected by Oracle Cloud's default block volume encryption (AES-256, with Oracle-managed keys). PostgreSQL itself does not encrypt its files.

The rest of ADR-001 and ADR-004 stays the same.

## Consequences

### Positive

- Production costs nothing to host
- No home hardware, electricity or home internet to depend on

### Negative

- Menlo depends on Oracle keeping the Always Free tier and the VM; losing the VM loses the database, since it holds the only copy
- The disk is small, so anything that grows on it, such as database backups, needs a limit

## Related Documents

- [ADR-001: Hosting Strategy](adr-001-hosting-strategy.md)
- [ADR-004: Linux Deployment Host](adr-004-linux-deployment-host.md)
- [Persistence](../reference/persistence.md)
- [Deployment guide](../../deployment/README.md)
