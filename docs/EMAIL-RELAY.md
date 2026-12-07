# Optional mail relay with DKIM

ScoutPages sends email (invitations, approvals, event and post notices) through any SMTP server, SendGrid or Mailgun.
If you'd rather send from your own domain without a third-party account, the Docker stack includes an optional
**Postfix relay** ([`boky/postfix`](https://hub.docker.com/r/boky/postfix)). It accepts mail from the app on the
private Docker network, signs it with **DKIM** for your domain, and delivers it. It can deliver directly, or pass it
to your provider's SMTP server, which is the most reliable choice.

```
ScoutPages ──SMTP :587 (internal network)──▶ mail (Postfix + OpenDKIM) ──▶ recipients' mail servers
                                                       └─ or ─▶ RELAYHOST (SendGrid, SES, Gmail, your ISP…)
```

## Should you use it?

- **Deliverability needs more than DKIM.** Mail sent straight from a home or small-office connection is often
  rejected. Many internet providers block outgoing port 25, and residential IP addresses are on spam blocklists.
  Unless your server has a static IP address with reverse DNS set to your mail host name, set `RELAYHOST` so the
  relay passes mail to an SMTP service. Your DKIM signature still goes along.
- **With a provider account,** you can point the app straight at it (`EMAIL_PROVIDER=smtp`, `sendgrid` or `mailgun`)
  instead. The relay helps when you want your own DKIM key, a single place to change providers, or a queue that
  retries while the provider is down.

## 1. Turn it on

**Docker Compose** (`docker/docker-compose.yml`). In `.env`, set:

```ini
EMAIL_PROVIDER=smtp
EMAIL_FROM=noreply@example.org      # its domain must be MAIL_DOMAIN
SMTP_HOST=mail
SMTP_PORT=587
SMTP_SECURITY=none                  # private Docker network; the relay isn't published outside
SMTP_USERNAME=                      # blank: the relay accepts the app without a password

MAIL_DOMAIN=example.org
MAIL_HOSTNAME=mail.example.org
MAIL_DKIM_SELECTOR=mail
MAIL_RELAYHOST=[smtp.sendgrid.net]:587   # optional (recommended), with:
MAIL_RELAYHOST_USERNAME=apikey
MAIL_RELAYHOST_PASSWORD=<your provider's SMTP password or API key>
```

Then start it with the `mail` profile:

```bash
docker compose -f docker/docker-compose.yml --env-file .env --profile mail up -d --build
```

**TrueNAS** (`docker/docker-compose.truenas.yml`):
1. Create the `dkim` and `mail-spool` folders in the app's dataset.
2. Uncomment the `mail:` service and fill in the values marked `CHANGE`.
3. Set the app's `EMAIL_PROVIDER`, `SMTP_HOST`, `SMTP_PORT` and `SMTP_SECURITY` as above.
4. **Save** (see [TRUENAS.md](TRUENAS.md)).

## 2. Publish the DNS records

On first start the relay creates a DKIM key for `MAIL_DOMAIN` in the `dkim` folder (`data/dkim`, or the dataset's
`dkim` folder on TrueNAS). Next to the private key, the `.txt` file is the DNS record to publish. The relay's log also
shows it. Keep the folder: a new key means publishing a new record.

Add these records at your DNS provider (replace `example.org`, the selector and the values):

| Name | Type | Value |
|---|---|---|
| `mail._domainkey.example.org` | TXT | `v=DKIM1; h=sha256; k=rsa; p=MIIBIjANBg…` (from the `.txt` file; join quoted pieces into one value if your DNS host asks) |
| `example.org` | TXT | SPF: `v=spf1 include:sendgrid.net -all` when using a relay host (use your provider's `include:`), or `v=spf1 ip4:<your public IP> -all` when sending directly |
| `_dmarc.example.org` | TXT | `v=DMARC1; p=quarantine; rua=mailto:dmarc@example.org` (start with `p=none` to watch reports first) |

When sending directly (no relay host), also:
- **Reverse DNS (PTR):** your public IP must point back to `MAIL_HOSTNAME`. Your internet provider sets this.
- **A record:** `MAIL_HOSTNAME` must point to your public IP.

## 3. Check it

- **System → Email test** sends one right away and shows the error if it fails.
- Send yourself an invitation from the site (**Invite**). If it doesn't arrive, look at the relay's log
  (`docker compose logs mail`, or TrueNAS: **Apps → scoutpages → Workloads → mail → logs**). Each message's
  delivery status is there.
- Open the received email's headers (Gmail: **⋮ → Show original**). `DKIM: PASS` with `d=example.org`, `SPF: PASS`
  and `DMARC: PASS` mean it's set up. Tools like mail-tester.com score a test message.
- `Client host rejected: Access denied` in the relay's log: the app connected from an address the relay doesn't
  trust, usually IPv6 (TrueNAS app networks have it). The compose files set `POSTFIX_mynetworks` to every private
  IPv4 and IPv6 range; keep that line when you copy the relay's settings.
- `connect to …[2607:…]:25: Network is unreachable`: the relay tried the recipient's IPv6 address, and the container
  network has no IPv6 route out. `POSTFIX_smtp_address_preference: "ipv4"` (in the compose files) tries IPv4 first.
- `connect to …:25: Connection timed out`: your internet provider blocks outgoing port 25. Set `RELAYHOST` (and its
  user name and password) to your email provider's SMTP server.

## Notes

- Only the app can send through the relay: it isn't published outside Docker, and it only signs and relays mail
  from `MAIL_DOMAIN` (`ALLOWED_SENDER_DOMAINS`).
- The `mail-spool` folder keeps queued mail across restarts. The relay retries for several days if a server or the
  relay host is unreachable.
- Pin the image (`boky/postfix:<version>`) once it works, and update it now and then like the app.
