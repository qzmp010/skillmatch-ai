# Deployment

The [online demo](https://dm8ayqxqsdwpp.cloudfront.net) runs on one small AWS server behind Amazon CloudFront. It is
a read-only version of the application with fictional data. The full application, with editing and optional AI skill
extraction, runs locally ([local setup](LOCAL_SETUP.md)).

## Architecture

```mermaid
flowchart LR
    visitor([Visitor]) -->|HTTPS| cf[Amazon CloudFront]
    admin([Administrator]) --> ssm[AWS Systems Manager]
    cf -->|VPC origin| web
    ssm -.->|administration| server

    subgraph server["EC2 t4g.small in a private network, us-east-2 (Docker Compose)"]
        web["web<br/>Caddy + React"] -->|allowed requests| api["api<br/>ASP.NET Core"]
        api -->|read-only login| db[("db<br/>PostgreSQL + pgvector")]
        api -->|model identity| gate["gate<br/>Caddy gateway"]
        gate --> ollama["ollama<br/>EmbeddingGemma"]
    end
```

| Part | Role |
|---|---|
| CloudFront | Public HTTPS address. Caches static files, never API responses. |
| VPC origin | Connects CloudFront to the server privately. The server has no public IPv4 address. |
| Server | `t4g.small` (2 Arm CPUs, 2 GiB memory), Amazon Linux 2023 ARM64, encrypted 20 GB gp3 disk, 2 GB swap, standard CPU credits. |
| `web` | Caddy serves the React and TypeScript frontend and passes a short list of requests to the API. |
| `api` | The same ASP.NET Core API as the local application. |
| `db` | PostgreSQL 17 with pgvector. |
| `gate`, `ollama` | EmbeddingGemma on Ollama, reachable from the API only through a small Caddy gateway. |
| Systems Manager | Administration. The server makes outbound IPv6 connections only; there is no public SSH. |

| File | Purpose |
|---|---|
| `deploy/aws/stack.yaml` | CloudFormation template for all AWS resources |
| `deploy/Dockerfile.api`, `deploy/Dockerfile.web` | Container images |
| `deploy/compose.prod.yaml` | Containers, networks and memory limits |
| `deploy/Caddyfile`, `deploy/gate.Caddyfile` | Public request list and rate limits; embedding gateway |
| `deploy/deploy.sh` | Installs, updates or rolls back a version |
| `deploy/run.sh`, `deploy/skillmatch.service` | Starts the demo in a safe order and restarts it after a failure |
| `deploy/smoke.sh` | Checks what the public site allows and refuses |

## Deploying

Commands use bash and run from the repository root. Replace values in `<angle brackets>`. You need Docker, the AWS CLI
with the Session Manager plugin, and a signed-in AWS profile. Set the Region once with `export AWS_REGION=us-east-2`.

### 1. Build and package

Keep release files outside the repository:

```bash
version=<version>; release=<release-folder>
for image in api web; do
  docker build --platform linux/arm64 -f deploy/Dockerfile.$image -t skillmatch-$image:$version .
done
docker save skillmatch-api:$version skillmatch-web:$version | gzip > $release/skillmatch-$version.tar.gz
(cd $release && shasum -a 256 skillmatch-$version.tar.gz > skillmatch-$version.tar.gz.sha256)
curl -fL -o $release/docker-compose-linux-aarch64 \
  https://github.com/docker/compose/releases/download/v5.8.1/docker-compose-linux-aarch64
```

`deploy.sh` verifies both checksums before using the files. Dependencies and base images are pinned.

### 2. Create the AWS resources

Create an SSH key for file copies, then look up the two Region-specific IDs the template needs:

```bash
ssh-keygen -t ed25519 -f <key-file>
aws ssm get-parameter --query Parameter.Value --output text \
  --name /aws/service/ami-amazon-linux-latest/al2023-ami-kernel-default-arm64
aws ec2 describe-managed-prefix-lists --query 'PrefixLists[0].PrefixListId' --output text \
  --filters Name=prefix-list-name,Values=com.amazonaws.global.cloudfront.origin-facing
```

Create a change set, review it, then run it. Running it starts billable resources:

```bash
aws cloudformation create-change-set --stack-name skillmatch --change-set-name first-deploy \
  --change-set-type CREATE --capabilities CAPABILITY_IAM --template-body file://deploy/aws/stack.yaml \
  --parameters ParameterKey=ImageId,ParameterValue=<image-id> \
    ParameterKey=CloudFrontPrefixListId,ParameterValue=<prefix-list-id> \
    "ParameterKey=SshPublicKey,ParameterValue=$(cat <key-file>.pub)"
aws cloudformation describe-change-set --stack-name skillmatch --change-set-name first-deploy
aws cloudformation execute-change-set --stack-name skillmatch --change-set-name first-deploy
```

CloudFront then creates its own security group, `CloudFront-VPCOrigins-Service-SG`, in the new network. Update the
stack with a second change set that sets `CloudFrontSecurityGroupId` to that group's ID and keeps every other
parameter (`UsePreviousValue=true`). The server then accepts traffic only from this account's CloudFront origins.

Keep using the same `ImageId` in later updates. Changing it replaces the server and its disk.

### 3. Copy the release

Add a host to `~/.ssh/config` that connects through Session Manager:

```
Host skillmatch-demo
  HostName <instance-id>
  User ec2-user
  IdentityFile <key-file>
  ProxyCommand aws ssm start-session --target %h --document-name AWS-StartSSHSession --parameters portNumber=%p
```

```bash
scp deploy/deploy.sh deploy/run.sh deploy/compose.prod.yaml deploy/skillmatch.service \
  $release/skillmatch-$version.tar.gz $release/skillmatch-$version.tar.gz.sha256 \
  $release/docker-compose-linux-aarch64 skillmatch-demo:upload/
```

### 4. Install

```bash
ssh skillmatch-demo
sudo systemd-run --unit skillmatch-deploy /home/ec2-user/upload/deploy.sh <version>
sudo journalctl -fu skillmatch-deploy
```

Running it as a service lets it continue if the connection drops. With the public site closed, `deploy.sh`:

1. checks and loads the images, and creates random database passwords on the first run;
2. downloads the embedding model on the first run;
3. backs up an existing database, applies migrations, sets up the read-only login and adds the fictional data;
4. prepares the 85 vectors (80 employees and 5 development projects), saving employees one at a time so that an
   interrupted run continues where it stopped. The 10 projects reserved for testing are always skipped;
5. starts the demo service and waits for the site to open.

The first installation took 34 minutes, mostly preparing vectors at the server's baseline CPU speed.

On every start, `run.sh` keeps the site closed while it checks the data, all 85 vectors and the exact model version,
and makes one test embedding. It then closes the embedding gateway, confirms that the gateway refuses embedding
requests, and opens the site. If any check fails, the site stays closed.

### 5. Verify

```bash
./deploy/smoke.sh https://<distribution>.cloudfront.net
```

## Security

- **Public requests.** Caddy allows only the pages, the listed read requests and matching. Creating, editing, archiving,
  extraction, embedding and administrative requests are refused, and the demo build hides the editing controls.
- **No public embedding generation.** Two independent barriers prevent it. The gateway refuses embedding requests
  while the site is open, and the API's database login can't write vectors. Matching uses only prepared vectors.
- **Separate database accounts.** The public API has a login that can only read application data. The owner login is
  used only for maintenance while the site is closed, and its password never reaches the public containers.
- **Limits.** Each visitor can run 10 matches and make 120 API requests a minute; overall limits are 40 and 600. At most
  three matches run at once. Visitors are identified by an address that CloudFront sets and visitors can't forge.
- **Network.** The server accepts only web traffic from CloudFront. SSH, the API, PostgreSQL and Ollama aren't publicly
  reachable, and the containers are separated into internal networks.
- **Server.** Containers run without Linux capabilities, and the application containers have read-only file systems.
  Instance metadata requires session tokens, which containers can't obtain, and the server's role allows only Session
  Manager.
- **Claude.** The online demo has no Anthropic API key, and AI skill extraction is unavailable.

## Performance

Measured on the deployed server, with vectors already prepared:

| Matching | Median on the server | Median from a remote computer |
|---|---|---|
| Traditional | 10 ms | 135 ms |
| AI-powered | 87 ms | 222 ms |
| Hybrid | 88 ms | 272 ms |

| Measurement | Result |
|---|---|
| 30 simultaneous matches | All succeeded; the slowest took 2.2 s |
| Lowest available memory | 528 MB |
| Disk use | 9.3 GB of 20 GB; 12.9 GB at its peak during installation |

These are small measurements of one deployment, separate from the [formal evaluation](EVALUATION_RESULTS.md) of matching
quality. They don't show production-scale performance or long-term reliability. Matching is slower when the server has
used up its CPU credits.

## Cost

The design keeps costs low: one small server, with no public IPv4 address, load balancer, NAT gateway or managed database.

| Resource | Estimate per month, before credits |
|---|---|
| `t4g.small` server | $12.26 |
| 20 GB gp3 disk | $1.60 |
| CloudFront, light traffic | A few cents |
| **Total** | **About $14** |

The estimate leaves out promotional compute discounts. Hosting isn't permanently free:

- **Free Tier allowances** cover limited use of some services each month, such as CloudFront data transfer and page
  requests. They don't cover matching requests or data sent to the server.
- **Promotional credits** pay for other usage but are temporary. Once credits or a Free account plan end, hosting
  either costs money or stops.

## Maintenance and recovery

| Procedure | Tested locally | Verified on AWS |
|---|---|---|
| First installation and startup checks | Yes | Yes |
| Automatic recovery after a reboot | Yes | Yes |
| Public request checks (`smoke.sh`) | Yes | Yes |
| Application update and rollback | Yes | No |
| Database backup and restoration | Yes | No |
| Operating system updates, shutdown and removal | No | No |

**Health.** The System status page shows whether each service is available. On the server, use
`systemctl status skillmatch` and `journalctl -u skillmatch`.

**Restarts.** The demo starts with the server and repeats all startup checks; after a reboot on AWS it reopened in under a
minute. After 10 failed starts in an hour it stays closed. Fix the cause, then run
`sudo systemctl reset-failed skillmatch && sudo systemctl start skillmatch`.

**Security updates.** Run `sudo dnf upgrade --releasever=latest`, then `sudo reboot`. Base images are updated by changing
their pinned versions and deploying a new version.

**Application updates.** Repeat steps 1, 3 and 4 with a new version name. The site is closed during the update. If the new
version doesn't open, the site stays closed and the last two working versions are kept.

**Rollback.** Run `sudo /opt/skillmatch/deploy.sh <previous-version>`. If that version is no longer on the server, copy its
release files first and run the copied `deploy.sh`. Migrations aren't reversed, so they must stay compatible with the
previous version.

**Backup.** `deploy.sh` backs up the database before each update and keeps the last five files in
`/opt/skillmatch/backups`, on the server's own disk. To make one manually:

```bash
sudo -i
cd /opt/skillmatch && umask 077
docker exec skillmatch-demo-db-1 pg_dump -U skillmatch -Fc skillmatch_demo > backups/manual.dump
```

**Restoration.** Restore into a separate database first and check it:

```bash
docker exec skillmatch-demo-db-1 createdb -U skillmatch skillmatch_restore
docker exec -i skillmatch-demo-db-1 pg_restore -U skillmatch -d skillmatch_restore --exit-on-error < backups/manual.dump
docker exec skillmatch-demo-db-1 psql -U skillmatch skillmatch_restore -c 'SELECT count(*) FROM employee_embeddings'
docker exec skillmatch-demo-db-1 dropdb -U skillmatch skillmatch_restore
```

The demo data never changes, so the simplest full recovery is a new installation, which recreates the data and vectors.

**Costs.** Check the Bills and Credits pages in the AWS Billing console regularly, and set budget alerts. Budgets send
warnings; they don't stop spending.

**Temporary shutdown.** `aws ec2 stop-instances --instance-ids <instance-id>` takes the site offline and stops the server
charge. The disk is still billed. Use `start-instances` to reopen it.

**Permanent removal.** This deletes the server, its disk and its backups. The order matters, because the server's security
group refers to the one managed by CloudFront:

1. Update the stack with `CloudFrontSecurityGroupId` set to an empty value and every other parameter unchanged.
2. When the update finishes, run `aws cloudformation delete-stack --stack-name skillmatch`.
3. If the network can't be deleted because the CloudFront-managed security group still exists, wait for CloudFront to
   remove it, then delete the stack again.
4. Check that no servers, disks or CloudFront distributions remain.
