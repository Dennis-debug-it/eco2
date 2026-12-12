# Browser tests

`pilot.spec.ts` works in the app as an accountant would, on the books that `deploy/pilot/pilot.py` builds for Mlima
Facilities Ltd (January to March 2026):

1. Signs in to the pilot tenant and opens the company.
2. Checks the bank account shows as reconciled at 31 March.
3. Enters and posts a sales invoice for April.
4. Records the customer's receipt against it.
5. Opens April's VAT return and settles it onto VAT payable.

Each step saves a screenshot to `e2e-screenshots/`. The tests run in order and depend on each other, and step 5 can
only run once per tenant, so a re-run needs a fresh pilot tenant.

## In CI

`.github/workflows/e2e.yml` runs everything on each pull request that touches the app, the API or the deployment, and keeps the screenshots,
the Playwright report and the pilot's `checks.csv` as an artifact of the run.

## Locally

```bash
docker compose up -d --build
tenant=$(python3 -c 'import uuid; print(uuid.uuid4())')
python3 -I deploy/pilot/pilot.py --url http://localhost:8080 --tenant "$tenant"
cd frontend
npx playwright install chromium
mkdir -p e2e-screenshots
PILOT_TENANT="$tenant" npm run e2e
```
