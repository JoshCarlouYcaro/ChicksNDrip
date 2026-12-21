-- OPTIONAL. The app creates its own tables and turns on row level security every time it starts,
-- and it creates the image bucket automatically when SUPABASE_URL and SUPABASE_SERVICE_KEY are set.
-- Run this in the Supabase SQL editor only if you want to apply the same things by hand.

-- 1) Public bucket for product images.
insert into storage.buckets (id, name, public)
values ('product-images', 'product-images', true)
on conflict (id) do nothing;

-- 2) Block the Supabase Data API (anon / authenticated keys) from reading or writing the app tables.
--    The app connects as the database owner, which is not affected by row level security.
do $$
declare t text;
begin
  foreach t in array array[
    'Users', 'Categories', 'Products', 'Orders', 'OrderItems', 'InventoryLogs',
    'Expenses', 'AppSettings', 'DeviceSubscriptions', 'DataProtectionKeys', 'AuditLogs', 'StockPools', 'StockPoolLogs'
  ]
  loop
    if to_regclass(format('public.%I', t)) is not null then
      execute format('alter table public.%I enable row level security', t);
    end if;
  end loop;
end $$;
