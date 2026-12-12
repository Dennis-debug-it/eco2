import { expect, test, type Locator, type Page } from "@playwright/test";

/**
 * The pilot flow in the browser, on the books deploy/pilot/pilot.py built for Mlima Facilities Ltd (January to March 2026):
 * sign in, see the reconciled bank account, then trade one month by hand: a sales invoice, the customer's receipt, the VAT
 * return and its settlement. April 2026 is untouched by the pilot, so its figures are this test's alone.
 */

const tenant = process.env.PILOT_TENANT;
const user = "accountant@mlima.example";
const shots = process.env.E2E_SCREENSHOTS ?? "e2e-screenshots";

test.describe.configure({ mode: "serial" });

let page: Page;
let companyPath = "";
let invoiceNumber = "";

test.beforeAll(async ({ browser }) => {
  test.skip(!tenant, "PILOT_TENANT is not set: run deploy/pilot/pilot.py --tenant first (e2e/README.md).");
  page = await browser.newPage();
});

test.afterAll(async () => {
  await page?.close();
});

/** Chooses the option of a native select whose text starts with the given words (options read "C300 Name (KES)"). */
async function choose(select: Locator, startsWith: string) {
  await expect(select.locator("option", { hasText: startsWith }).first()).toBeAttached();
  const value = await select.evaluate(
    (el, text) => [...(el as HTMLSelectElement).options].find((o) => o.text.trim().startsWith(text))?.value ?? "",
    startsWith,
  );
  expect(value, `an option starting "${startsWith}"`).not.toBe("");
  await select.selectOption(value);
}

const shot = (name: string) => page.screenshot({ path: `${shots}/${name}.png`, fullPage: true });

test("signs in to the pilot tenant and opens Mlima Facilities", async () => {
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  await page.getByLabel("Tenant").fill(tenant!);
  await page.getByLabel("User").fill(user);
  await page.getByRole("button", { name: "Sign in with all permissions" }).click();

  await expect(page.getByRole("heading", { name: "Companies" })).toBeVisible();
  await page.getByText("Mlima Facilities Ltd").click();
  await expect(page).toHaveURL(/\/c\/[0-9a-f-]{36}/);
  companyPath = new URL(page.url()).pathname.match(/^\/c\/[0-9a-f-]{36}/)![0];
  await shot("01-overview");
});

test("shows the bank account reconciled at 31 March", async () => {
  await page.goto(`${companyPath}/bank-accounts`);
  const row = page.getByRole("row", { name: /KCB-KES/ });
  await expect(row).toContainText("31 Mar 2026");
  await row.click();
  await expect(page.getByText(/reconciled to 31 Mar 2026/)).toBeVisible();
  await shot("02-bank-account");
});

test("enters and posts a sales invoice", async () => {
  await page.goto(`${companyPath}/sales-invoices/new`);
  await choose(page.getByLabel("Customer", { exact: true }), "C300 ");
  await page.getByLabel("Date", { exact: true }).fill("2026-04-10");
  await choose(page.getByLabel("Account, line 1"), "4200 ");
  await page.getByLabel("Description, line 1").fill("April maintenance visit");
  await page.getByLabel("Quantity, line 1").fill("1");
  await page.getByLabel("Unit price, line 1").fill("10000");
  await choose(page.getByLabel("VAT, line 1"), "VAT16");
  await expect(page.getByRole("row", { name: /^Total/ })).toContainText("11,600.00");
  await shot("03-invoice-form");
  await page.getByRole("button", { name: "Save draft" }).click();

  await expect(page.getByRole("heading", { name: /\(draft\)/ })).toBeVisible();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  const heading = page.getByRole("heading", { name: /^Sales invoice (?!\(draft\))/ });
  await expect(heading).toBeVisible();
  invoiceNumber = ((await heading.textContent()) ?? "").replace(/^Sales invoice\s+/, "").trim();
  expect(invoiceNumber).not.toBe("");
  await expect(page.getByText("Posted", { exact: true }).first()).toBeVisible();
  await shot("04-invoice-posted");
});

test("records the customer's receipt against the invoice", async () => {
  await page.goto(`${companyPath}/receipts/new`);
  await choose(page.getByLabel("Customer", { exact: true }), "C300 ");
  await page.getByLabel("Date", { exact: true }).fill("2026-04-20");
  await choose(page.getByLabel("Received into", { exact: true }), "1110 ");
  await page.getByLabel("Reference", { exact: true }).fill("RTGS-E2E-0420");
  await page.getByLabel(`Allocate to ${invoiceNumber}`).fill("11600");
  await shot("05-receipt-form");
  await page.getByRole("button", { name: "Post receipt" }).click();

  await expect(page.getByText("Posted", { exact: true }).first()).toBeVisible();
  await expect(page.getByText("11,600.00").first()).toBeVisible();
  await shot("06-receipt-posted");
});

test("shows April's VAT return and settles it", async () => {
  await page.goto(`${companyPath}/tax/vat-return`);
  await page.getByLabel("From", { exact: true }).fill("2026-04-01");
  await page.getByLabel("To", { exact: true }).fill("2026-04-30");
  await expect(page.getByText("Output VAT", { exact: true })).toBeVisible();
  const settle = page.getByRole("button", { name: "Settle KES 1,600.00" });
  await expect(settle).toBeVisible();
  await shot("07-vat-return");
  await settle.click();

  await expect(page.getByText(/This period was settled on .*1,600\.00 moved to VAT payable/)).toBeVisible();
  await shot("08-vat-settled");
});
