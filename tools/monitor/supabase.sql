-- C-Range Cheque System: installations monitor
-- Run this once in Supabase: SQL Editor > New query > paste everything > Run.
-- The program (every PC) may only CALL the two report functions below. It cannot read anything.
-- Only C-Range staff signed in to the monitor (Authentication > Users) can read and edit.

create table if not exists public.installs (
  install_id      uuid primary key,
  company         text not null default '',
  pc_name         text not null default '',
  os              text not null default '',
  app_version     text not null default '',
  role            text not null default '',          -- Main PC / Connected PC / Single PC / Connected Mac / Single Mac
  last_user       text,
  server_running  boolean,                            -- main PC only
  ip              text,
  first_seen      timestamptz not null default now(),
  last_seen       timestamptz not null default now(),
  -- Kept by C-Range in the monitor (the program never changes these)
  license_status  text not null default 'Unknown'
                  check (license_status in ('Unknown', 'Trial', 'Licensed', 'Expired', 'Blocked')),
  license_until   date,
  note            text
);

create table if not exists public.events (
  id          bigserial primary key,
  install_id  uuid not null references public.installs(install_id) on delete cascade,
  at          timestamptz not null default now(),
  kind        text not null,                          -- installed / updated / crash / update failed / server stopped ...
  app_version text,
  message     text
);
create index if not exists events_by_install on public.events (install_id, at desc);
create index if not exists events_by_time on public.events (at desc);

alter table public.installs enable row level security;
alter table public.events   enable row level security;

drop policy if exists staff_read   on public.installs;
drop policy if exists staff_edit   on public.installs;
drop policy if exists staff_remove on public.installs;
drop policy if exists staff_read   on public.events;
drop policy if exists staff_remove on public.events;
create policy staff_read   on public.installs for select to authenticated using (true);
create policy staff_edit   on public.installs for update to authenticated using (true) with check (true);
create policy staff_remove on public.installs for delete to authenticated using (true);
create policy staff_read   on public.events   for select to authenticated using (true);
create policy staff_remove on public.events   for delete to authenticated using (true);

-- "I am here" from a PC: adds it the first time, then keeps its details and last-seen time up to date.
-- Notes "installed" and "updated from x to y" by itself. Answers with the PC's license status.
create or replace function public.report(p jsonb) returns text
language plpgsql security definer set search_path = public as $$
declare
  v_id      uuid;
  v_version text := left(coalesce(p->>'version', ''), 20);
  v_old     text;
  v_new     boolean;
  v_ip      text;
  v_lic     text;
begin
  begin v_id := (p->>'install_id')::uuid; exception when others then return null; end;
  if v_id is null then return null; end if;

  v_ip := left(split_part(coalesce((current_setting('request.headers', true)::json)->>'x-forwarded-for', ''), ',', 1), 45);
  select app_version into v_old from installs where install_id = v_id;
  v_new := not found;

  insert into installs as i (install_id, company, pc_name, os, app_version, role, last_user, server_running, ip)
  values (v_id, left(coalesce(p->>'company', ''), 200), left(coalesce(p->>'pc', ''), 80), left(coalesce(p->>'os', ''), 120),
          v_version, left(coalesce(p->>'role', ''), 20), left(p->>'user', 60), (p->>'server')::boolean, v_ip)
  on conflict (install_id) do update set
    company        = case when excluded.company <> '' then excluded.company else i.company end,
    pc_name        = excluded.pc_name,
    os             = excluded.os,
    app_version    = excluded.app_version,
    role           = excluded.role,
    last_user      = coalesce(excluded.last_user, i.last_user),
    server_running = coalesce(excluded.server_running, i.server_running),
    ip             = excluded.ip,
    last_seen      = now();

  if v_new then
    insert into events (install_id, kind, app_version, message) values (v_id, 'installed', v_version, 'First report from this PC');
  elsif v_old is distinct from v_version and v_version <> '' then
    insert into events (install_id, kind, app_version, message)
    values (v_id, 'updated', v_version, 'Updated from ' || coalesce(nullif(v_old, ''), '?') || ' to ' || v_version);
  end if;

  select license_status into v_lic from installs where install_id = v_id;
  return v_lic;
end $$;

-- Something went wrong on a PC (at most 100 reports per PC per day)
create or replace function public.report_problem(p jsonb) returns void
language plpgsql security definer set search_path = public as $$
declare
  v_id uuid;
begin
  begin v_id := (p->>'install_id')::uuid; exception when others then return; end;
  if v_id is null or not exists (select 1 from installs where install_id = v_id) then return; end if;
  if (select count(*) from events where install_id = v_id and at > now() - interval '1 day') >= 100 then return; end if;
  insert into events (install_id, kind, app_version, message)
  values (v_id, left(coalesce(p->>'kind', 'problem'), 40), left(p->>'version', 20), left(p->>'message', 2000));
end $$;

revoke all on function public.report(jsonb) from public;
revoke all on function public.report_problem(jsonb) from public;
grant execute on function public.report(jsonb) to anon, authenticated;
grant execute on function public.report_problem(jsonb) to anon, authenticated;
