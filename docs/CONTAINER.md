# Running in a container

The image is built with the .NET SDK's own container support, so there is no Dockerfile. It uses the small "chiseled" ASP.NET base image, which has no shell. It runs as a non-root user and serves HTTP on port 8085.

## Get the image

Each release is pushed to GitHub's container registry, from version 0.1.1 on. The compose file below uses it, so `docker compose up -d` pulls it for you. To fetch it by hand:

```powershell
docker pull ghcr.io/kineticsoftware/chordly:latest
```

Use `ghcr.io/kineticsoftware/chordly:0.2.0` to pin a version. To update later, take the newest `docker-compose.yml`, run `docker compose pull`, then `docker compose up -d`. A new release can add settings that only the new file passes to the container.

## Or build it yourself

This builds the image into your local Docker. Nothing is pushed anywhere.

```powershell
dotnet publish src/Chordly -t:PublishContainer
```

Then tell compose to use your build by setting `CHORDLY_IMAGE=chordly:latest` in `.env` or in your shell.

## Set up the secrets

Make two files next to `docker-compose.yml`. Git ignores both.

- `.bot-token` holds the Discord bot token.
- `.mcp-http-token` holds a bearer token for clients.

The server listens on all addresses inside the container, so it refuses to start without that bearer token. It needs 16 characters or more. `openssl rand -hex 24` makes a good one.

Compose hands both files to the container as Docker secrets. They are mounted read-only under `/run/secrets`. They appear neither in `docker inspect` nor in the container's environment.

Other settings go in an optional `.env`. See `.env.example`.

## Start it

```powershell
docker compose up -d
claude mcp add discord --transport http http://127.0.0.1:8085/mcp --header "Authorization: Bearer <contents of .mcp-http-token>"
```

On a Linux host the container user (1654) must be able to read the two files. For example, run `chmod 444 .bot-token .mcp-http-token`.

## What the compose file does

`docker-compose.yml` does the following:

- It names the project `chordly`, so containers and volumes are called that whatever the folder is called.
- It publishes the port on loopback only.
- It restarts the container unless you stop it.
- It keeps the bot name and profile settings in a named volume, `chordly-data`. The volume is mounted on the app user's home folder so it is writable.
- It runs with a read-only filesystem and no extra capabilities.

Docker's health check runs `dotnet /app/Chordly.dll --healthcheck`, because the image has no curl. That flag asks the server's own `/healthz` and exits 0 when it answers. It works the same way outside Docker.

After a code change, build the image again and run `docker compose up -d`.

## Without compose

```powershell
docker run -d -p 127.0.0.1:8085:8085 -e CHORDLY_DISCORD_TOKEN_FILE=/run/secrets/discord_token -e CHORDLY_HTTP_TOKEN_FILE=/run/secrets/mcp_http_token -v ${PWD}/.bot-token:/run/secrets/discord_token:ro -v ${PWD}/.mcp-http-token:/run/secrets/mcp_http_token:ro -v chordly-data:/home/app ghcr.io/kineticsoftware/chordly:latest
```

If you built the image yourself, use `chordly` as the image name at the end of that command.

You can pass `-e CHORDLY_DISCORD_TOKEN=... -e CHORDLY_HTTP_TOKEN=...` instead of the token files.

Every setting in [CONFIGURATION.md](CONFIGURATION.md) is an environment variable, so any of them can be passed with `-e`. With a bind mount instead of a volume, the folder must be writable by user 1654.

## Related

- [HTTP-SERVER.md](HTTP-SERVER.md) explains the access rules and the tools page.
- [BOT-PROFILE.md](BOT-PROFILE.md) explains the persona file. With compose you can mount your own.
