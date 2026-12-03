-- C-Range Cheque System monitor: LICENSES (run once, after supabase.sql)
-- Supabase > SQL Editor > New query > paste everything > Run.
--
-- Each main PC, single PC and Mac has: its MAC addresses, the date and time it was installed,
-- a trial end date and a license end date. PCs connected to a main PC follow the main PC.

alter table public.installs add column if not exists macs          text[] not null default '{}';
alter table public.installs add column if not exists installed_at  timestamptz;
alter table public.installs add column if not exists trial_until   date;
alter table public.installs add column if not exists on_end        text check (on_end in ('readonly', 'lock', 'warning'));
alter table public.installs add column if not exists offline_days  int  check (offline_days between 1 and 365);
create index if not exists installs_by_mac on public.installs using gin (macs);

-- The defaults for new devices (changed in the monitor: the gear button)
create table if not exists public.license_settings (
  id           int primary key default 1 check (id = 1),
  trial_days   int  not null default 30 check (trial_days between 0 and 365),
  on_end       text not null default 'readonly' check (on_end in ('readonly', 'lock', 'warning')),
  offline_days int  not null default 14 check (offline_days between 1 and 365)
);
insert into public.license_settings (id) values (1) on conflict (id) do nothing;
alter table public.license_settings enable row level security;
drop policy if exists staff_read on public.license_settings;
drop policy if exists staff_edit on public.license_settings;
create policy staff_read on public.license_settings for select to authenticated using (true);
create policy staff_edit on public.license_settings for update to authenticated using (true) with check (true);

-- The report now also answers with the device's license
drop function if exists public.report(jsonb);
create function public.report(p jsonb) returns jsonb
language plpgsql security definer set search_path = public as $$
declare
  v_id        uuid;
  v_version   text := left(coalesce(p->>'version', ''), 20);
  v_macs      text[];
  v_installed timestamptz;
  v_old       text;
  v_new       boolean;
  v_ip        text;
  v_today     date := (now() at time zone 'Asia/Colombo')::date;
  s           license_settings;
  same        installs;
  r           installs;
begin
  begin v_id := (p->>'install_id')::uuid; exception when others then return null; end;
  if v_id is null then return null; end if;
  begin v_installed := nullif(p->>'installed', '')::timestamptz; exception when others then v_installed := null; end;
  if v_installed > now() then v_installed := now(); end if;

  select coalesce(array_agg(m), '{}') into v_macs
  from (select upper(left(x, 17)) m from jsonb_array_elements_text(coalesce(p->'macs', '[]'::jsonb)) x limit 8) t;

  select * into s from license_settings where id = 1;
  v_ip := left(split_part(coalesce((current_setting('request.headers', true)::json)->>'x-forwarded-for', ''), ',', 1), 45);
  select app_version into v_old from installs where install_id = v_id;
  v_new := not found;

  if v_new then
    -- The same device seen before (same network card), e.g. the program was removed and installed again:
    -- it keeps its old trial and license instead of starting a new trial
    if cardinality(v_macs) > 0 then
      select * into same from installs where macs && v_macs order by first_seen limit 1;
    end if;

    insert into installs (install_id, company, pc_name, os, app_version, role, last_user, server_running, ip,
                          macs, installed_at, trial_until, license_until, license_status, on_end, offline_days)
    values (v_id, left(coalesce(p->>'company', ''), 200), left(coalesce(p->>'pc', ''), 80), left(coalesce(p->>'os', ''), 120),
            v_version, left(coalesce(p->>'role', ''), 20), left(p->>'user', 60), (p->>'server')::boolean, v_ip,
            v_macs, coalesce(least(v_installed, same.installed_at), v_installed, now()),
            coalesce(same.trial_until, v_today + s.trial_days), same.license_until,
            coalesce(same.license_status, 'Unknown'), same.on_end, same.offline_days);

    insert into events (install_id, kind, app_version, message)
    values (v_id, 'installed', v_version,
            case when same.install_id is null then 'First report from this device'
                 else 'Installed again on a device seen before (' || coalesce(same.pc_name, '?') || '): it keeps its trial and license' end);
  else
    update installs i set
      company        = case when coalesce(p->>'company', '') <> '' then left(p->>'company', 200) else i.company end,
      pc_name        = left(coalesce(p->>'pc', ''), 80),
      os             = left(coalesce(p->>'os', ''), 120),
      app_version    = v_version,
      role           = left(coalesce(p->>'role', ''), 20),
      last_user      = coalesce(left(p->>'user', 60), i.last_user),
      server_running = coalesce((p->>'server')::boolean, i.server_running),
      ip             = v_ip,
      macs           = case when cardinality(v_macs) > 0 then v_macs else i.macs end,
      installed_at   = coalesce(least(i.installed_at, v_installed), i.installed_at, v_installed),
      trial_until    = coalesce(i.trial_until, v_today + s.trial_days),      -- devices from before licensing: a trial from now
      last_seen      = now()
    where i.install_id = v_id;

    if v_old is distinct from v_version and v_version <> '' then
      insert into events (install_id, kind, app_version, message)
      values (v_id, 'updated', v_version, 'Updated from ' || coalesce(nullif(v_old, ''), '?') || ' to ' || v_version);
    end if;
  end if;

  select * into r from installs where install_id = v_id;
  return jsonb_build_object(
    'blocked',       r.license_status = 'Blocked',
    'trial_until',   r.trial_until,
    'license_until', r.license_until,
    'on_end',        coalesce(r.on_end, s.on_end),
    'offline_days',  coalesce(r.offline_days, s.offline_days),
    'today',         v_today);
end $$;

revoke all on function public.report(jsonb) from public;
grant execute on function public.report(jsonb) to anon, authenticated;
