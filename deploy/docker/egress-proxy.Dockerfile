# syntax=docker/dockerfile:1
FROM alpine:3.22
RUN apk add --no-cache squid
COPY deploy/docker/egress-proxy/squid.conf /etc/squid/squid.conf
COPY deploy/docker/egress-proxy/entrypoint.sh /usr/local/bin/egress-proxy
RUN sed -i 's/\r$//' /usr/local/bin/egress-proxy /etc/squid/squid.conf && chmod +x /usr/local/bin/egress-proxy
USER squid
EXPOSE 3128
ENTRYPOINT ["/usr/local/bin/egress-proxy"]
