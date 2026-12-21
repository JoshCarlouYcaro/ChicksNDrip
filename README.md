# Chicks N' Drip - POS, online ordering, inventory and expenses (ASP.NET Core 8)

Runs on Linux, deploys with Docker on Render, database and images on Supabase.

## What is inside

- **Admin** (`/Admin`): dashboard (sales, COGS, expenses, profit, payment breakdown, delivery fees, online order stats),
  categories, products (with "Sold out / Not available" toggle), inventory, expenses, settings, test data.
- **Cashier** (`/Pos`): two modes in one screen: **Manual POS** and **Online orders**. Cashiers move each online order through
  Waiting, Preparing, On the way and Delivered, or cancel it. New orders play a sound and send a phone/tablet notification.
- **Customers** (`/Order`): no login. Tap "Continue as guest" on the login page (or share the `/Order` link). They see the same
  menu as the POS, enter name, mobile number and delivery address (block and lot), pay Cash or GCash, and get an order ID with a
  live tracking page (Waiting for order, Preparing, On the way).

## Sizes (1 pc, 2 pcs, Box of 4)

Sizes are typed in by the admin, nothing is hard-coded.

1. Admin > **Sizes and options** > **Add size list** (for example `Chicken pieces`), then **Add size** for each one:
   name (`1 pc`, `2 pcs`, `Box of 4`), **price**, and **pieces used from stock** (`1`, `2`, `4`).
2. Admin > **Products** > edit a product > **Sizes**: choose the list. Tick *Use this product's own sizes and prices* if one product needs
   different prices than the shared list (you type them on the page that opens after saving).
3. On the POS and the customer page every size shows as its own button with its own price. A sale takes `pieces used x quantity` out of the
   shared stock, so 2 x `2 pcs` and 1 x `Box of 4` take 8 pieces. Void, cancel and remove put back exactly the pieces that were taken.
4. Receipts, online order cards, tracking and Sales records show the size on every line, and old orders keep the size they were sold with.

The cost price of a product that uses sizes is the cost of **one piece**. Sub-categories (Pieces, Box...) are optional labels under a category.

### Upgrading an existing database
The app adds the new tables and columns by itself on start-up. To do it by hand, run `supabase/variants.sql` in the Supabase SQL Editor:
step 0 only reads, step 1 only adds what is missing, step 2 must return no rows.

## Shared stock (one chicken supply for many products)

When several products come from the same supply, give them one shared stock instead of counting each separately.

1. Admin > **Inventory** > **Add shared stock**: name it (for example `Chicken`), enter the pieces in stock (for example `100`).
2. Admin > **Products** > edit a product > **Stock source**: choose the shared stock, and set **Pieces used per 1 sold**
   (`1` for a one-piece meal, `5` for a poppers order that uses 5 pieces, and so on).
3. Every product linked to the shared stock now shows how many can still be sold, and one sale of any of them lowers the same count.
   With 100 pcs, Regular and Boneless (1 pc each) show 100, Poppers (5 pcs each) shows 20. Sell one Boneless: Regular and Boneless show 99, Poppers shows 19.

Both the cashier screen and the customer page respect it, including a cart that mixes products from the same stock.
Void, cancel and remove put the pieces back into the shared stock. Rice and other items can keep their own stock.
Use **Add stock** to restock, and **Edit** to set a new count after checking the freezer (saved as an adjustment).

### Upgrading an existing database
The app adds the new tables and columns by itself on start-up. To do it by hand in Supabase, run `supabase/stock_pools.sql`.

## Reports, records and safe delete

- **Dashboard**: overall total sales (all time), today at a glance, online orders today and the latest transactions.
- **Sales reports** (`/Admin/Reports`): Today, Yesterday, This week, Last week, This month, Last month, This year, All time
  or a custom range, with sales by day (or by month for long ranges), payment breakdown and best sellers.
- **Sales records** (`/Admin/Records`): every order with filters, search and paging, plus **Void** (keeps the record) and
  **Remove** (deletes the record).
- **Removing anything** (orders, products, categories, expenses, users) opens a dialog where you must type `REMOVE`
  (capital letters). The server checks it again, saves a copy of the record in the audit log and deletes it in one database
  transaction, so nothing disappears without a log entry. Removing an order also returns its stock to inventory.
  A product that already has sales is hidden instead of deleted.
- **Audit logs** (`/Admin/AuditLogs`): searchable and filterable list of everything that was removed, by whom and when.
- **Users** (`/Admin/Users`): add Admin or Cashier accounts and remove the ones you no longer need.

### Upgrading an existing database
The app creates the `AuditLogs` table by itself on start-up. To create it by hand in Supabase, run
`supabase/audit_logs.sql` in the SQL Editor.

## Run locally

```bash
dotnet restore
dotnet build -c Release
dotnet run
```

Open http://localhost:5080. A SQLite file is created in `App_Data/`. Demo logins (only when `ADMIN_PASSWORD` /
`CASHIER_PASSWORD` are not set): `admin` / `admin123` and `cashier` / `cashier123`.

If you ran an older version of this project against the same database, delete `App_Data/chicksndrip.db` (or drop the
tables in Postgres) once. The tables are created by the app and are not altered afterwards.

## Supabase setup (database + image storage)

1. Create a project at supabase.com (pick the region closest to you).
2. Click **Connect**, choose **Session pooler**, copy the URI and replace the password.
   Use the session pooler, not the "Direct connection": direct is IPv6-only on the free plan and Render cannot reach it.
   Special characters in the password must be URL-encoded (or use a password with letters and numbers only).
3. Put that URI in the `DATABASE_URL` environment variable. On start, the app creates its tables and turns on row level
   security so the Supabase Data API cannot expose them.
4. For permanent product images, open **Project Settings > API Keys**, copy the **secret** key (or the legacy
   `service_role` key), and set `SUPABASE_URL` (the Project URL) and `SUPABASE_SERVICE_KEY`. The `product-images`
   bucket is created automatically. Keep this key private: it must only live in server environment variables.
5. `supabase/setup.sql` does the same things by hand if you prefer the SQL editor.
6. If an upload says "new row violates row-level security policy", `SUPABASE_SERVICE_KEY` holds the publishable or anon key.
   Storage only lets the **secret** key (`sb_secret_...`) or the legacy `service_role` key bypass its security rules.
   Admin > Settings shows "WRONG KEY" when this is the problem.

Free Supabase projects pause after about a week without activity. Open the dashboard to resume one.

## Order alerts on phones and tablets

On the device at the counter: open `/Pos`, tap the bell **Alerts**. Allow notifications.

- Android and computers: works in the browser, even when the tab is in the background.
- iPhone / iPad (iOS or iPadOS 16.4+): open the site in Safari, Share > **Add to Home Screen**, open it from the Home Screen
  icon, then tap the bell. Without this, iOS cannot show background notifications.
- While the POS screen is open it also plays a repeating sound until the order is accepted.
- Admin > Settings has **Send a test alert**.

Alert keys (VAPID) are generated once and stored in the database. Set `VAPID_SUBJECT` to your own email.

## Environment variables

| Variable | Purpose |
|---|---|
| `DATABASE_URL` | PostgreSQL URL (Supabase session pooler). Not set = SQLite. |
| `ADMIN_PASSWORD`, `CASHIER_PASSWORD` | Passwords for the two accounts, read on the first start only. |
| `SUPABASE_URL`, `SUPABASE_SERVICE_KEY`, `SUPABASE_BUCKET` | Supabase Storage for product images. Not set = local disk. |
| `APP_TIMEZONE` | Business time zone. Default `Asia/Manila`. |
| `VAPID_SUBJECT` | Your contact email for push notifications, as `mailto:you@example.com`. |
| `UPLOAD_PATH` | Local image folder (only used when Supabase Storage is not configured). |

## Deploy on Render

1. Push this folder to a GitHub repository.
2. Render > **New > Web Service** > pick the repository. Render detects the `Dockerfile`.
3. Choose the same region as your Supabase project if possible. Add the environment variables above.
4. Advanced > **Health Check Path**: `/healthz`. Create the service.

Or use the Blueprint: **New > Blueprint** and select the repository (`render.yaml`).

Render free web services sleep after inactivity, so the first visit can take a while, and order alerts only arrive while
the service is awake. Use a paid instance for a shop that takes orders all day.
