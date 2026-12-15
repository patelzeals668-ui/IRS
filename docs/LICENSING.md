# Licensing

- New installs run a **45-day trial** (max 5 users, Excel exports marked "TRIAL VERSION"; PDF exports have no trial marking).
- After the trial, or when a license expires, PlantReport becomes **read-only**: reports can still be previewed,
  but exports and changes are disabled until a valid license is installed.
- Setting the system clock back by more than 2 hours is detected and also switches to read-only.

## License keys

A key is `base64url(JSON payload).base64url(ECDSA P-256 / SHA-256 signature)`. The app embeds only the **public** key
(`backend/src/PlantReport.Licensing/license-public.pem`); keys cannot be forged without the vendor's private key.

Payload: license id, customer, edition, machine code (or `*` for any machine), max users, issue and optional expiry date.

## Issuing (vendor)

```bash
# once: create the vendor key pair (keep license-private.pem OFFLINE and out of git)
dotnet run --project backend/tools/PlantReport.LicenseTool -- keygen --out ~/plantreport-keys
#   then copy license-public.pem into backend/src/PlantReport.Licensing/ and rebuild

# per customer: they send the Machine code shown on the License page
dotnet run --project backend/tools/PlantReport.LicenseTool -- issue --key ~/plantreport-keys/license-private.pem \
  --customer "Acme Foods Ltd" --machine 6041-2A97-09C2-E582 --days 365 --max-users 10 --edition Standard --out acme.lic

dotnet run --project backend/tools/PlantReport.LicenseTool -- verify --license acme.lic
```

The customer pastes the key on **License -> Install license key**.

> The public key committed in this repository was generated for development. Generate your own production key pair
> before the first release and keep the private key in a secure location (e.g. an offline machine or a vault).

## Third-party licenses

PDF generation uses QuestPDF under its Community license, which is free only for organisations below USD 1M annual
revenue. A commercial QuestPDF license is required before selling PlantReport if that threshold applies.
