# In a container

```sh
scripts/publish-server.sh linux-x64 && scripts/server-image.sh linux-x64 rose-server     # or linux-arm64 for both
docker run --rm -v rose:/data rose-server keygen --out server.key                          # once
docker run -d --name rose --restart unless-stopped -v rose:/data -p 7777:7777/udp -p 7777:7777/tcp rose-server
docker logs rose                                                                           # has the address for the game
```

It runs with accounts and daily backups, and keeps all of it in the volume `rose`. Other options go after the image's name, in
place of those: `run --key server.key --rooms 20`. For the status page in there, add `--status 0.0.0.0:7780`, and
`-p 127.0.0.1:7780:7780` before the image's name.
