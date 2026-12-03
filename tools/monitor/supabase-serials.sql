-- C-Range Cheque System monitor: LICENSE SERIAL NUMBERS (run once, after supabase-license.sql)
-- Supabase > SQL Editor > New query > paste everything > Run. (Safe to run again after an update of this file.)
--
-- C-Range makes a serial number in the monitor and gives it to the customer. The customer types it in
-- Settings > License > Activate. One serial number = one device (a main PC, a single PC or a Mac).

create table if not exists public.serials (
  serial       text primary key,                   -- CRCS-XXXXX-XXXXX-XXXXX-XXXXX
  company      text not null default '',
  valid_days   int  check (valid_days between 1 and 3650),   -- licensed for this long from activation …
  valid_until  date,                                         -- … or until this date
  on_end       text check (on_end in ('readonly', 'lock', 'warning')),
  note         text,
  created_at   timestamptz not null default now(),
  install_id   uuid references public.installs(install_id) on delete set null,   -- the device using it
  activated_at timestamptz,
  revoked      boolean not null default false,
  check (valid_days is not null or valid_until is not null)
);
create index if not exists serials_by_install on public.serials (install_id);

-- Made for one device (chosen in the monitor): only that device can activate it
alter table public.serials add column if not exists for_install uuid references public.installs(install_id) on delete set null;

alter table public.serials enable row level security;
drop policy if exists staff_all on public.serials;
create policy staff_all on public.serials for all to authenticated using (true) with check (true);

-- A device activates a serial number (the program calls this; it cannot read the list of serial numbers)
create or replace function public.activate(p jsonb) returns jsonb
language plpgsql security definer set search_path = public as $$
declare
  v_id     uuid;
  v_norm   text := regexp_replace(upper(coalesce(p->>'serial', '')), '[^A-Z0-9]', '', 'g');
  v_today  date := (now() at time zone 'Asia/Colombo')::date;
  v_until  date;
  sr       serials;
  dev      installs;
  other    installs;
  s        license_settings;
begin
  begin v_id := (p->>'install_id')::uuid; exception when others then return jsonb_build_object('error', 'This device is not known.'); end;
  select * into dev from installs where install_id = v_id;
  if not found then
    return jsonb_build_object('error', 'This device has not reached C-Range yet. Check the internet connection and try again.');
  end if;

  -- At most 10 wrong serial numbers per device per hour
  if (select count(*) from events where install_id = v_id and kind = 'activation failed'
        and at > now() - interval '1 hour') >= 10 then
    return jsonb_build_object('error', 'Too many wrong serial numbers. Try again in an hour.');
  end if;

  select * into sr from serials where regexp_replace(serial, '[^A-Z0-9]', '', 'g') = v_norm for update;
  if not found or sr.revoked or length(v_norm) < 10 then
    insert into events (install_id, kind, app_version, message)
    values (v_id, 'activation failed', dev.app_version, 'Wrong serial number: ' || left(coalesce(p->>'serial', ''), 40));
    return jsonb_build_object('error', 'This serial number is not valid. Check it and try again, or contact C-Range.');
  end if;

  -- Already used on another device? Allowed only if it is the same device (same network card), e.g. installed again
  if sr.install_id is not null and sr.install_id <> v_id then
    select * into other from installs where install_id = sr.install_id;
    if found and not (other.macs && dev.macs and cardinality(dev.macs) > 0) then
      insert into events (install_id, kind, app_version, message)
      values (v_id, 'activation failed', dev.app_version, 'Serial ' || sr.serial || ' is used on ' || coalesce(other.pc_name, 'another device'));
      return jsonb_build_object('error', 'This serial number is already used on another device (' || coalesce(other.pc_name, '?') ||
                                         '). Ask C-Range to move it to this device.');
    end if;
  end if;

  -- Made for one device: only that one (or the same device installed again: same network card)
  if sr.for_install is not null and sr.for_install <> v_id then
    select * into other from installs where install_id = sr.for_install;
    if found and not (other.macs && dev.macs and cardinality(dev.macs) > 0) then
      insert into events (install_id, kind, app_version, message)
      values (v_id, 'activation failed', dev.app_version, 'Serial ' || sr.serial || ' is for ' || coalesce(other.pc_name, 'another device'));
      return jsonb_build_object('error', 'This serial number was made for another device (' || coalesce(other.pc_name, '?') ||
                                         '). Type it on that device, or ask C-Range for a serial number for this one.');
    end if;
  end if;

  v_until := coalesce(sr.valid_until,
                      coalesce((sr.activated_at at time zone 'Asia/Colombo')::date, v_today) + sr.valid_days);

  update serials set install_id = v_id, activated_at = coalesce(activated_at, now()) where serial = sr.serial;
  update installs set
    license_until = v_until,
    on_end        = coalesce(sr.on_end, on_end),
    company       = case when company = '' then sr.company else company end,
    note          = case when coalesce(note, '') = '' and sr.note is not null then sr.note else note end
  where install_id = v_id;

  insert into events (install_id, kind, app_version, message)
  values (v_id, 'activated', dev.app_version, 'Serial ' || sr.serial || ': licensed until ' || to_char(v_until, 'DD Mon YYYY'));

  select * into s from license_settings where id = 1;
  select * into dev from installs where install_id = v_id;
  return jsonb_build_object(
    'blocked',       dev.license_status = 'Blocked',
    'trial_until',   dev.trial_until,
    'license_until', dev.license_until,
    'on_end',        coalesce(dev.on_end, s.on_end),
    'offline_days',  coalesce(dev.offline_days, s.offline_days),
    'today',         v_today);
end $$;

revoke all on function public.activate(jsonb) from public;
grant execute on function public.activate(jsonb) to anon, authenticated;
