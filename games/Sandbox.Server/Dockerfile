# The dedicated server as a container. scripts/server-image.sh builds it.
# Everything it keeps is in /data: the key, and with --accounts the players.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled
ARG TARGETARCH
COPY --chown=app:app data /data
COPY sandbox-server-linux-${TARGETARCH} /sandbox-server
USER app
WORKDIR /data
VOLUME /data
EXPOSE 7777/udp 7777/tcp
ENTRYPOINT ["/sandbox-server"]
CMD ["run", "--key", "server.key", "--accounts", "accounts", "--backups", "backups"]
