-- 0017: ULTIMATE, a second paid tier above premium (2026-12-19).
--
-- Premium:  FrameBoost 2x, Smooth Motion, the crosshair.
-- Ultimate: everything in premium, plus FrameBoost Auto and 3x to 10x, per
--           game profiles, the live overlay, crosshair pro, early access.
--
-- Ultimate INCLUDES premium: every check that asked "premium?" (is_premium,
-- premium_status, the Discord role, the public count) now also answers yes
-- for ultimate, so nothing an ultimate user had is taken away by accident.
--
-- PEOPLE WHO BOUGHT PREMIUM BEFORE ULTIMATE EXISTED KEEP 3x TO 5x. They paid
-- for premium while 3x was in it (since 1.5.3), and a lifetime purchase that
-- loses features later is a refund and a bad review. plan_status() reports
-- them as 'legacy'; the app lets legacy premium use 2x to 5x. Auto and 6x to
-- 10x stay ultimate. The cut-off is the moment this migration runs, kept in
-- plan_settings so it can be moved if the release slips:
--   update public.plan_settings set value = '2027-01-10T00:00:00Z' where key = 'ultimate_cutover';
--
-- What decides a purchase's tier: the Stripe Payment Link's metadata
-- product=ultimate (copied onto the checkout session). No metadata = premium,
-- so every existing link keeps doing exactly what it did.

-- ---------------------------------------------------------------------------
-- settings
-- ---------------------------------------------------------------------------
create table if not exists public.plan_settings (
    key   text primary key,
    value text not null
);
alter table public.plan_settings enable row level security;   -- no policy: only definer functions read it

insert into public.plan_settings (key, value)
values ('ultimate_cutover', to_char(now() at time zone 'utc', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'))
on conflict (key) do nothing;

-- ---------------------------------------------------------------------------
-- codes carry their tier
-- ---------------------------------------------------------------------------
alter table public.premium_codes
    add column if not exists product text not null default 'premium';
do $$ begin
    alter table public.premium_codes
        add constraint premium_codes_product_check check (product in ('premium', 'ultimate'));
exception when duplicate_object then null; end $$;

-- ---------------------------------------------------------------------------
-- premium checks: ultimate counts as premium
-- ---------------------------------------------------------------------------
create or replace function public.is_premium()
returns boolean
language sql
stable
security invoker
set search_path = public
as $$
    select exists (
        select 1
        from public.entitlements
        where user_id = auth.uid()
          and product in ('premium', 'ultimate')
          and (valid_until is null or valid_until > now())
    );
$$;
grant execute on function public.is_premium() to authenticated;

create or replace function public.premium_status()
returns json
language sql
stable
security invoker
set search_path = public
as $$
    with live as (
        select valid_until
        from public.entitlements
        where user_id = auth.uid()
          and product in ('premium', 'ultimate')
          and (valid_until is null or valid_until > now())
    )
    select json_build_object(
        'active', exists (select 1 from live),
        'until', case
                     when exists (select 1 from live where valid_until is null) then null
                     else (select max(valid_until) from live)
                 end
    );
$$;
grant execute on function public.premium_status() to authenticated;

-- ---------------------------------------------------------------------------
-- plan_status(): the tier question the app asks from 1.6 on
-- ---------------------------------------------------------------------------
-- { "plan": "free" | "premium" | "ultimate",
--   "legacy": bool,        premium bought before ultimate existed (keeps 3x-5x)
--   "lifetime": bool,      the plan does not expire (for the upgrade offer)
--   "until": timestamptz } end of the plan, null when lifetime or free
-- security definer only to read plan_settings; every row read is the caller's.
create or replace function public.plan_status()
returns json
language plpgsql
stable
security definer
set search_path = public
as $$
declare
    uid uuid := auth.uid();
    cutover timestamptz;
    tier text;
begin
    if uid is null then
        return json_build_object('plan', 'free', 'legacy', false, 'lifetime', false, 'until', null);
    end if;
    select value::timestamptz into cutover from public.plan_settings where key = 'ultimate_cutover';

    if exists (select 1 from public.entitlements where user_id = uid and product = 'ultimate'
               and (valid_until is null or valid_until > now())) then
        tier := 'ultimate';
    elsif exists (select 1 from public.entitlements where user_id = uid and product = 'premium'
                  and (valid_until is null or valid_until > now())) then
        tier := 'premium';
    else
        return json_build_object('plan', 'free', 'legacy', false, 'lifetime', false, 'until', null);
    end if;

    return (
        with live as (
            select valid_until, created_at
            from public.entitlements
            where user_id = uid and product = tier
              and (valid_until is null or valid_until > now())
        )
        select json_build_object(
            'plan', tier,
            'legacy', tier = 'premium' and cutover is not null
                      and exists (select 1 from live where created_at < cutover),
            'lifetime', exists (select 1 from live where valid_until is null),
            'until', case when exists (select 1 from live where valid_until is null) then null
                          else (select max(valid_until) from live) end
        )
    );
end;
$$;
revoke all on function public.plan_status() from public, anon;
grant execute on function public.plan_status() to authenticated;

-- ---------------------------------------------------------------------------
-- manager codes: premium or ultimate
-- ---------------------------------------------------------------------------
-- The old three-argument version is replaced by one with p_product last and
-- defaulting to premium, so the manager page and the app as they are now
-- (three named arguments) keep creating premium codes unchanged.
drop function if exists public.create_premium_code(int, int, text);
create or replace function public.create_premium_code(
    p_duration_days int,
    p_max_uses int default 1,
    p_note text default null,
    p_product text default 'premium')
returns text
language plpgsql
security definer
set search_path = public
as $$
declare
    c text;
begin
    if not public.is_manager() then
        raise exception 'not allowed' using errcode = '42501';
    end if;
    if p_duration_days is not null and p_duration_days <= 0 then
        raise exception 'duration must be positive or null';
    end if;
    if p_max_uses is null or p_max_uses <= 0 then
        raise exception 'max uses must be positive';
    end if;
    if p_product not in ('premium', 'ultimate') then
        raise exception 'unknown product';
    end if;

    loop
        c := public.new_code_text();
        begin
            insert into public.premium_codes (code, created_by, duration_days, max_uses, note, product)
            values (c, auth.uid(), p_duration_days, p_max_uses, nullif(trim(p_note), ''), p_product);
            return c;
        exception when unique_violation then
            -- next attempt
        end;
    end loop;
end;
$$;
grant execute on function public.create_premium_code(int, int, text, text) to authenticated;

-- Same list with the tier added; the return type changes, so drop first.
drop function if exists public.list_premium_codes();
create or replace function public.list_premium_codes()
returns table (code text, created_at timestamptz, duration_days int,
               max_uses int, uses int, active boolean, note text, product text)
language plpgsql
security definer
set search_path = public
as $$
begin
    if not public.is_manager() then
        raise exception 'not allowed' using errcode = '42501';
    end if;
    return query
        select pc.code, pc.created_at, pc.duration_days, pc.max_uses, pc.uses, pc.active, pc.note, pc.product
        from public.premium_codes pc
        order by pc.created_at desc;
end;
$$;
grant execute on function public.list_premium_codes() to authenticated;

-- ---------------------------------------------------------------------------
-- website purchases: the code carries the tier that was bought
-- ---------------------------------------------------------------------------
drop function if exists public.issue_purchase_code(text, text, text, timestamptz, text, text);
create or replace function public.issue_purchase_code(
    p_session     text,
    p_plan        text,
    p_stripe_ref  text,
    p_valid_until timestamptz,
    p_note        text,
    p_email       text,
    p_product     text default 'premium')
returns text
language plpgsql
security definer
set search_path = public
as $$
declare
    c text;
begin
    select code into c from public.purchases where session_id = p_session;
    if c is not null then return c; end if;

    loop
        c := public.new_code_text();
        begin
            insert into public.premium_codes (code, created_by, duration_days, max_uses, note, stripe_ref, valid_until, product)
            values (c, null, null, 1, p_note, p_stripe_ref, p_valid_until,
                    case when p_product = 'ultimate' then 'ultimate' else 'premium' end);
            exit;
        exception when unique_violation then
            -- next attempt
        end;
    end loop;

    insert into public.purchases (session_id, plan, code, buyer_email)
    values (p_session, p_plan, c, nullif(lower(trim(p_email)), ''));
    return c;
end;
$$;
revoke all on function public.issue_purchase_code(text, text, text, timestamptz, text, text, text) from public, anon, authenticated;
grant execute on function public.issue_purchase_code(text, text, text, timestamptz, text, text, text) to service_role;

-- ---------------------------------------------------------------------------
-- redeem: the entitlement gets the code's tier
-- ---------------------------------------------------------------------------
create or replace function public.redeem_premium_code(p_code text)
returns text
language plpgsql
security definer
set search_path = public
as $$
declare
    uid uuid := auth.uid();
    c public.premium_codes%rowtype;
    normalized text := upper(regexp_replace(coalesce(p_code, ''), '\s', '', 'g'));
begin
    if uid is null then
        raise exception 'not signed in' using errcode = '42501';
    end if;

    select * into c from public.premium_codes where code = normalized for update;
    if not found then return 'not_found'; end if;
    if not c.active then return 'inactive'; end if;
    if c.valid_until is not null and c.valid_until <= now() then return 'inactive'; end if;
    if c.uses >= c.max_uses then return 'used_up'; end if;
    if exists (select 1 from public.code_redemptions where code = c.code and user_id = uid) then
        return 'already_redeemed';
    end if;

    insert into public.code_redemptions (code, user_id) values (c.code, uid);
    update public.premium_codes set uses = uses + 1 where code = c.code;

    if c.stripe_ref is not null then
        insert into public.entitlements (user_id, product, source, external_ref, valid_until)
        values (uid, c.product, 'stripe', c.stripe_ref, c.valid_until)
        on conflict (user_id, product, source, external_ref)
            do update set valid_until = excluded.valid_until;
    else
        insert into public.entitlements (user_id, product, source, external_ref, valid_until)
        values (uid, c.product, 'code', c.code,
                case when c.duration_days is null then null
                     else now() + make_interval(days => c.duration_days) end)
        on conflict (user_id, product, source, external_ref) do nothing;
    end if;

    return 'ok';
end;
$$;
grant execute on function public.redeem_premium_code(text) to authenticated;

-- ---------------------------------------------------------------------------
-- the website counter counts ultimate as premium too
-- ---------------------------------------------------------------------------
create or replace function public.public_stats()
returns json
language sql
stable
security definer
set search_path = public
as $$
    select json_build_object(
        'accounts', (select count(*) from public.profiles),
        'premium', (select count(distinct user_id)
                    from public.entitlements
                    where product in ('premium', 'ultimate')
                      and (valid_until is null or valid_until > now())),
        'at', now()
    );
$$;
revoke all on function public.public_stats() from public;
grant execute on function public.public_stats() to anon, authenticated;
