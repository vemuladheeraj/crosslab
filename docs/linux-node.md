# Linux node installation

> The containerised Linux agent in the Compose stack is tested, and so is a natively run agent in another Linux system on the same machine. A node on a separate physical host has **not** been tested yet. Traffic is encrypted both ways ([how](deployment.md#traffic-between-the-control-plane-and-nodes)).

On the node (Docker Engine installed, this repository checked out):

```sh
docker build -f deploy/docker/node-agent.Dockerfile -t crosslab-node-agent .
docker network create crosslab-agent
docker build -f deploy/docker/egress-proxy.Dockerfile -t crosslab-egress-proxy .
docker run -d --name crosslab-egress-proxy --restart unless-stopped \
  --cap-drop ALL --security-opt no-new-privileges crosslab-egress-proxy
docker run -d --name crosslab-agent --restart unless-stopped --user 0 \
  --network crosslab-agent -p <node-private-ip>:5090:5090 \
  -v /var/run/docker.sock:/var/run/docker.sock -v crosslab-agent-state:/var/lib/crosslab-agent \
  -e Agent__ControlPlaneUrl=https://<control-plane-name>/ \
  -e Agent__RegistrationToken=<your-token> \
  -e Agent__NodeName=<unique-name> \
  -e Agent__Runtime__Connectivity=Network \
  -e Agent__Runtime__EgressProxyContainer=crosslab-egress-proxy \
  -e Agent__Gateway__ListenUrl=https://0.0.0.0:5090 \
  -e Agent__Gateway__AdvertisedUrl=https://<node-private-ip>:5090 \
  crosslab-node-agent
```

Use the production overlay on the control plane, so that the node reaches it over HTTPS ([deployment.md](deployment.md)). Instead of the registration token you can put a one-time code from the Nodes page into `Agent__RegistrationToken`. The node then belongs to your organization, and the code is used up; after that the node uses its own secret.

Firewall port 5090 so that only the control plane can reach it.
