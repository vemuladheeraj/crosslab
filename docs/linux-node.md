# Linux node installation

> The containerised Linux agent in the Compose stack is tested. A separate remote Linux host has **not** been tested yet, and traffic is plain HTTP, so use this only on a trusted private network.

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
  -e Agent__ControlPlaneUrl=http://<control-plane-host>:5080/ \
  -e Agent__RegistrationToken=<your-token> \
  -e Agent__NodeName=<unique-name> \
  -e Agent__Runtime__Connectivity=Network \
  -e Agent__Runtime__EgressProxyContainer=crosslab-egress-proxy \
  -e Agent__Gateway__ListenUrl=http://0.0.0.0:5090 \
  -e Agent__Gateway__AdvertisedUrl=http://<node-private-ip>:5090 \
  crosslab-node-agent
```

On the control plane, publish the API on an address the node can reach (the Compose file binds to `127.0.0.1`), add that host name to `CROSSLAB_ALLOWED_HOSTS`, and replace the default registration token.

Firewall port 5090 so that only the control plane can reach it.
