# Kubernetes Queue-Depth Autoscaler

A custom Kubernetes autoscaler that scales a pool of worker pods based on the
**depth of a message queue**, rather than on CPU or memory. Built in .NET, it
reconstructs a production autoscaling pattern from a hybrid environment
(on-premises Kubernetes cluster + cloud message queue).

The whole stack runs **locally at zero cost** using [k3d](https://k3d.io) and the
[Azurite](https://github.com/Azure/Azurite) storage emulator.

---

## Why a custom autoscaler (and not HPA or KEDA)?

This is the core design decision of the project.

- **The Horizontal Pod Autoscaler (HPA)** scales on CPU/memory. Those signals do
  **not** reflect load when the bottleneck is a queue: a worker can be idle on CPU
  while thousands of messages pile up behind it.
- **KEDA** is the idiomatic way to scale on queue length, and it's an excellent
  fit for **cloud-managed clusters**.
- In a **hybrid / on-premises** topology — where the control logic lives outside
  the cluster and reaches it over the network — a small, explicit custom
  controller avoids introducing new in-cluster infrastructure, and keeps the
  scaling policy fully under your control and easy to reason about.

The trade-off is deliberate: KEDA where it fits, a custom controller where the
environment makes simplicity and control the better choice.

---

## How it works

The autoscaler implements the classic **control loop**: it continuously drives the
*actual* state toward a *desired* state — the same reconciliation pattern that
Kubernetes itself uses for ReplicaSets, but driven by queue depth.

```
        ┌──────────────────┐
        │   Producer       │   enqueue
        └────────┬─────────┘
                 ▼
        ┌──────────────────┐
        │  Storage Queue   │   "facturas"
        └───┬──────────┬───┘
   dequeue  │          │  ApproximateMessagesCount
   ┌────────┘          └──────────┐
   ▼                              ▼
┌──────────────┐        ┌────────────────────────┐
│  Worker x N  │        │  Monitor (Function)    │
│  (competing  │        │  timer trigger / 10s   │
│  consumers)  │        │                        │
└──────────────┘        │  measure → decide → act│
   ▲                    └───────────┬────────────┘
   │  PATCH /scale                  │
   │  (Kubernetes API)              │
   └────────────────────────────────┘
```

Each tick (every 10 seconds), the Monitor:

1. **Measures** — reads `ApproximateMessagesCount` from the queue.
2. **Decides** — computes the desired replica count:
   `clamp(ceil(depth / messagesPerReplica), minReplicas, maxReplicas)`.
3. **Acts** — reads the current replica count, and **only if it differs** from the
   desired value, patches the worker Deployment's `scale` subresource through the
   Kubernetes API (the same operation `kubectl scale` performs under the hood).

Patching only the `scale` subresource maps cleanly to a least-privilege RBAC
policy: in-cluster, the controller would need nothing more than `get`/`patch` on
`deployments/scale`.

---

## Components

| Path            | What it is                                                                 |
|-----------------|----------------------------------------------------------------------------|
| `QueueWorker/`  | .NET worker (console). Consumes the queue (receive → process → delete) as a competing consumer. Multi-stage Dockerfile, deployed as a Deployment. |
| `QueueMonitor/` | Azure Function (.NET isolated worker, timer trigger). The autoscaler itself: measure → decide → act. |
| `QueueProducer/`| .NET console app that enqueues test messages to drive load.                |
| `K8s/`          | Kubernetes manifests (Azurite Deployment + Service, worker Deployment).     |

---

## Tech stack

- **.NET 10** (isolated worker model for Azure Functions)
- **Azure.Storage.Queues** — queue client (works against Azurite or real Azure Storage)
- **KubernetesClient** — official .NET client for the Kubernetes API
- **k3d** — lightweight Kubernetes (k3s) running in Docker, for local development
- **Azurite** — local Azure Storage emulator
- **Azure Functions Core Tools v4**

---

## Running it locally

### Prerequisites

- Docker
- [k3d](https://k3d.io) and `kubectl`
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local)

### Steps

```bash
# 1. Create the local cluster
k3d cluster create autoscaler-lab

# 2. Deploy Azurite (queue emulator) into the cluster
kubectl apply -f K8s/azurite.yaml

# 3. Build the worker image and import it into the cluster
cd QueueWorker
docker build -t queue-worker:dev .
k3d image import queue-worker:dev -c autoscaler-lab
cd ..

# 4. Deploy the worker
kubectl apply -f K8s/worker.yaml

# 5. Expose Azurite (blob + queue) to the host for the local Function and producer
kubectl port-forward deployment/azurite 10000:10000 10001:10001
```

Then, in separate terminals:

```bash
# Start the autoscaler (run from the Function's own folder)
cd QueueMonitor
cp local.settings.json.example local.settings.json   # first time only
dotnet run
```

```bash
# Generate load and watch the autoscaler react
cd QueueProducer
dotnet run
```

Watch the cluster react in real time:

```bash
kubectl get pods -w
```

You'll see the worker Deployment scale up as the queue fills and scale back down
to the minimum as it drains — without ever running `kubectl scale` by hand.

---

## Configuration

The Monitor reads its policy from environment variables (see
`QueueMonitor/local.settings.json.example`):

| Setting               | Meaning                                          | Example |
|-----------------------|--------------------------------------------------|---------|
| `MESSAGES_PER_REPLICA`| Target messages handled per worker replica        | `5`     |
| `MIN_REPLICAS`        | Minimum replicas kept alive (always one consumer) | `1`     |
| `MAX_REPLICAS`        | Upper bound on replicas                            | `10`    |
| `MAX_QUEUE_DEPTH`     | Depth above which an alert is logged              | `100`   |
| `WORKER_DEPLOYMENT`   | Name of the Deployment to scale                   | `queue-worker` |
| `WORKER_NAMESPACE`    | Namespace of that Deployment                       | `default` |

> **Note on the connection string:** the storage key in the example settings is
> Azurite's **well-known public development key** — it is identical for every
> Azurite install and is not a secret. Against real Azure Storage, this value would
> come from configuration / a secrets store, never from source control.

---

## Notes

- The local topology (the Function running outside the cluster and reaching the
  Kubernetes API over the network via kubeconfig) mirrors a hybrid production
  setup where the control plane lives in the cloud and the cluster is on-premises.
- The message count is *approximate* by design: queue length is eventually
  consistent, which is perfectly adequate for threshold-based scaling decisions.
