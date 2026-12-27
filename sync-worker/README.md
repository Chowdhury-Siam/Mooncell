# Optional manual encrypted backup storage
Deploy a private Worker per user. It stores password-encrypted documents, not browsing plaintext. A token authorizes all slots; use a different slot per profile.

1. Install Node.js and Wrangler, sign into Cloudflare.
2. Create a KV namespace: `npx wrangler kv namespace create SYNC_DATA`.
3. Paste its ID into wrangler.toml. Keep the legacy Durable Object binding/migration for deployment compatibility.
4. Set a high-entropy token (at least 32 characters) with `npx wrangler secret put SYNC_TOKEN`.
5. Deploy using `npx wrangler deploy`.
6. From Mooncell's manual Remote backup page use `https://<your-worker>.workers.dev/v1/backup/personal`, the token and encryption password.

Manual snapshots use eventually consistent KV; last upload replaces that slot. Keep independent local backups. Automatic device sync is retired in v0.8.0; redeploy existing Workers to return HTTP 410 on its old route. The legacy binding is inert, and existing server-side sync ciphertext is not automatically deleted.

Run `node --test src/index.test.mjs`. Deployment and native backup integration require testing.
