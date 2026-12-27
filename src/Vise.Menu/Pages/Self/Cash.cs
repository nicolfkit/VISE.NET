using System.Globalization;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed partial class SelfArea
{
    private const long WalletCap = 1_000_000, MaxCash = 999_999_999;
    private const uint CurrencyCash = 0x7C407083;
    private static readonly string[] Buckets = ["Wallet", "Bank", "Stash"];
    private static readonly uint[] Pathsets = [0x96F2DE61, 0x545AA73A, 0xA1768710];
    private const int Bank = 1;
    // Bank money must go through the game's transaction call, or it is not spendable.
    private const string NoBankDeposit = "Bank deposits need the game's transaction call: not available in this build";

    private static string CreditStatus(BankCredit status) => status switch
    {
        BankCredit.Submitted => "BuckMe deposit submitted",
        BankCredit.NotReady => "Bank inventory not ready",
        BankCredit.InvalidAmount => "Invalid BuckMe deposit amount",
        BankCredit.AccountFull => "BuckMe account is full (limit grows with story)",
        BankCredit.Refused => "Game refused BuckMe deposit",
        BankCredit.Faulted => "BuckMe transaction faulted (disabled for session)",
        _ => "BuckMe transaction unavailable on this build"
    };

    private void Deposit(long amount, string limit)
    {
        var status = _menu.Calls.CreditBank(amount, out long fits);
        if (status == BankCredit.Submitted)
            _menu.Toast($"BuckMe deposited +{Money(fits)}{(fits < amount ? " (account limit reached)" : "")}");
        else if (status == BankCredit.Unavailable) _menu.Toast(NoBankDeposit);
        else if (status != BankCredit.Unsupported) _menu.Toast(CreditStatus(status));
        else
        {
            long updated = AddCash(Bank, amount);
            _menu.Toast(updated >= 0 ? $"Bank Cash: {Money(updated)}{limit}"
                : "Could not update Bank cash (requires VISE::_ADD_CASH)");
        }
    }

    private int _bucket, _from = 1, _to;
    private long _transferAmount;

    private static string Money(long amount) =>
        (amount < 0 ? "-$" : "$") + Math.Abs(amount).ToString("N0", CultureInfo.InvariantCulture);

    private static long? ParseCash(string raw)
    {
        var text = raw.Trim(' ', '\t');
        if (text.StartsWith('$')) text = text[1..];
        var groups = text.Split(',');
        if (groups.Length > 1 && (groups[0].Length is 0 or > 3 || groups.Skip(1).Any(g => g.Length != 3))) return null;
        string digits = string.Concat(groups);
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) return null;
        return long.TryParse(digits, out long value) && value is >= 1 and <= MaxCash ? value : null;
    }

    // VISE::_ADD_CASH returns the new balance, or -1. A delta of 0 only reads.
    private long AddCash(int bucket, long delta)
    {
        var result = Context.Call(VISE_ADD_CASH, Pathsets[bucket], unchecked((ulong)delta));
        long balance = unchecked((long)result.Low);
        return result.Ok && result.Count > 0 && balance >= 0 ? balance : -1;
    }

    private bool ReadCash(int bucket, out long balance)
    {
        balance = 0;
        var ped = _menu.Player();
        if (ped.IsValid)
        {
            int inventory = Context.Call(INVENTORY_GET_INVENTORY_ID_FROM_PED, ped).Int32;
            if (inventory is not (0 or -1))
            {
                var result = Context.Call(INVENTORY_GET_ITEM_QUANTITY_IN_PATHSET, inventory, CurrencyCash, Pathsets[bucket]);
                if (result.Ok && result.Count > 0)
                {
                    balance = unchecked((long)result.Low);
                    return true;
                }
            }
        }
        balance = AddCash(bucket, 0);
        return balance >= 0;
    }

    private static (long Target, long Delta, bool Limited) Plan(int bucket, long balance, long amount, bool set)
    {
        long ceiling = bucket == 0 ? WalletCap : MaxCash;
        long native = Math.Clamp(balance, 0, MaxCash);
        if (set)
        {
            long value = Math.Clamp(amount, 0, ceiling);
            return (value, value - native, value != amount);
        }
        long safe = Math.Min(native, ceiling);
        long delta = Math.Clamp(amount, -safe, ceiling - safe);
        long target = safe + delta;
        // Upstream clamps an over-limit wallet down here, so that "Add Cash" removes money from the save.
        if (amount > 0 && target < native) return (native, 0, true);
        return (target, target - native, delta != amount || safe != balance);
    }

    private void ChangeCash(int bucket, long amount, bool set)
    {
        string name = Buckets[bucket];
        if (!ReadCash(bucket, out long balance))
        {
            _menu.Toast($"Could not read {name} cash");
            return;
        }
        var change = Plan(bucket, balance, amount, set);
        string limit = !change.Limited ? "" : bucket == 0 && change.Target > 0 ? " (wallet cap $1,000,000)" : " (clamped to safe range)";
        if (change.Delta == 0)
            _menu.Toast($"{name} Cash: {Money(balance)}{limit}");
        else if (bucket == Bank && change.Delta > 0)
            Deposit(change.Delta, limit);
        else
        {
            long updated = AddCash(bucket, change.Delta);
            _menu.Toast(updated >= 0 ? $"{name} Cash: {Money(updated)}{limit}"
                : $"Could not update {name} cash (requires VISE::_ADD_CASH)");
        }
    }

    private void Transfer()
    {
        int from = _from, to = _to;
        long amount = _transferAmount;
        string source = Buckets[from], destination = Buckets[to];
        long have = AddCash(from, 0), held = AddCash(to, 0);
        if (have < 0 || held < 0)
        {
            _menu.Toast($"Could not read {source} / {destination} cash (requires VISE::_ADD_CASH)");
            return;
        }
        long ceiling = to == 0 ? WalletCap : MaxCash;
        string? refused = from == to ? "From and To are the same bucket"
            : amount is < 1 or > MaxCash ? "Amount must be $1 to $999,999,999"
            : have < amount ? "Not enough money in the From bucket"
            : held > ceiling || amount > ceiling - held ? "To bucket would go over its limit" : null;
        if (refused != null) _menu.Toast("Transfer refused: " + refused);
        else if (to == Bank && TransferToBank(from, amount, source)) return;
        else if (AddCash(from, -amount) < 0) _menu.Toast($"Transfer failed: could not take from {source} (nothing moved)");
        else if (AddCash(to, amount) >= 0) _menu.Toast($"Transferred {Money(amount)} from {source} to {destination}");
        else if (AddCash(from, amount) >= 0) _menu.Toast($"Transfer failed: could not add to {destination}; {source} restored");
        else _menu.Toast($"Transfer failed: could not add to {destination} or restore {Money(amount)} to {source}");
    }

    // False when this build has no transaction call to use and the ordinary move applies.
    private bool TransferToBank(int from, long amount, string source)
    {
        var status = _menu.Calls.CreditBank(amount, out long fits);
        if (status == BankCredit.Unsupported) return false;
        if (status == BankCredit.Unavailable) _menu.Toast(NoBankDeposit);
        else if (status != BankCredit.Submitted || fits <= 0) _menu.Toast("Transfer refused: " + CreditStatus(status));
        else if (AddCash(from, -fits) >= 0)
            _menu.Toast($"Transferred {Money(fits)} from {source} to BuckMe{(fits < amount ? " (BuckMe limit reached)" : "")}");
        else _menu.Toast($"BuckMe deposited {Money(fits)} (could not debit {source})");
        return true;
    }

    private void RegisterCashRows(Page page)
    {
        page.Section("RECOVERY & CURRENCY (WALLET / BANK / STASH)");
        page.Action("Heal & Full Armor", "Restores max health (7-cell ABI) and all 6 body armor zones.", () => _menu.WithPlayer(ped =>
        {
            Batch3.HealFull(Context, ped);
            Batch3.RefillArmour(Context, ped);
            _menu.Toast("Health & 6-Zone Armor refilled");
        }));
        page.Action("Refill Armor (6-Zone)", "Restores all 6 body-part armor zones via _FORCE_SET_PED_ARMOUR_ON_BODY_PART.",
            () => _menu.WithPlayer(ped =>
            {
                float total = Batch3.RefillArmour(Context, ped);
                _menu.Toast(total > 0 ? $"6-Zone Armor refilled (total {total:0})" : "6-Zone Armor refilled");
            }));
        page.Action("Clean Ped / Clear Blood & Wetness", "Removes visible blood and wetness.", () => _menu.WithPlayer(ped =>
        {
            Clean(ped);
            _menu.Toast("Ped cleaned");
        }));
        page.Choice("Cash Bucket",
            "Select verified 1.0.2.1 currency bucket: Wallet (0x96F2DE61), Bank (0x545AA73A), or Stash (0xA1768710).",
            Buckets, () => _bucket, v =>
            {
                _bucket = v;
                _menu.Toast("Cash Bucket: " + Buckets[v]);
            });
        page.Action("Check All Cash Balances",
            "Reads Wallet (0x96F2DE61), Bank (0x545AA73A), and Stash (0xA1768710) CURRENCY_CASH balances.", () =>
            {
                var text = new string[3];
                bool any = false;
                for (int i = 0; i < 3; ++i)
                {
                    bool ok = ReadCash(i, out long value);
                    any |= ok;
                    text[i] = $"{Buckets[i]}: {(ok ? Money(value) : "N/A")}";
                }
                _menu.Toast(any ? string.Join(" | ", text) : "Currency inventory unavailable");
            });
        page.Live("Check Cash Balance", "Reads your current CURRENCY_CASH balance in the selected bucket.",
            () => Buckets[_bucket], () => _menu.Toast(ReadCash(_bucket, out long value)
                ? $"{Buckets[_bucket]} Cash: {Money(value)}" : $"{Buckets[_bucket]} cash inventory unavailable"));

        const string cashHelp = "Updates the selected bucket's cash. Wallet limit: $1,000,000 to protect BuckMe purchases. " +
            "Use Remove Cash or Set Cash to recover an over-limit wallet.";
        void Row(string label, long amount, bool set = false) =>
            page.Live(label, cashHelp, () => Buckets[_bucket], () => ChangeCash(_bucket, amount, set));
        foreach (long amount in new long[] { 1_000, 10_000, 100_000, 1_000_000 }) Row("Add Cash +" + Money(amount), amount);
        foreach (long amount in new long[] { 1_000, 10_000, 100_000, 1_000_000 }) Row("Remove Cash -" + Money(amount), -amount);
        Row("Set Cash to $10,000", 10_000, true);
        Row("Set Cash to $100,000", 100_000, true);

        void Amount(string label, string verb, int sign, bool set) => page.Text(label,
            verb + " a typed amount ($1 to $999,999,999; '$' and commas allowed) for the selected bucket via VISE::_ADD_CASH. Wallet limit: $1,000,000.",
            () => "", raw =>
            {
                if (ParseCash(raw) is { } value) ChangeCash(_bucket, value * sign, set);
                else _menu.Toast("Invalid amount: use $1 to $999,999,999");
            });
        Amount("Add Amount...", "Adds", 1, false);
        Amount("Remove Amount...", "Removes", -1, false);
        Amount("Set Amount...", "Reads the balance and sets", 1, true);

        page.Section("TRANSFER MONEY");
        page.Choice("From", "Bucket the money is taken from.", Buckets, () => _from, v => _from = v);
        page.Choice("To", "Bucket the money is added to. The wallet stays at or below $1,000,000.", Buckets, () => _to, v => _to = v);
        page.Text("Amount", "Amount to transfer ($1 to $999,999,999; '$' and commas allowed).",
            () => _transferAmount > 0 ? Money(_transferAmount) : "", raw =>
            {
                if (ParseCash(raw) is { } value)
                {
                    _transferAmount = value;
                    _menu.Toast("Transfer Amount: " + Money(value));
                }
                else _menu.Toast("Invalid amount: use $1 to $999,999,999");
            });
        page.Action("Transfer",
            "Takes the amount from the From bucket and adds it to the To bucket via VISE::_ADD_CASH. Refused when From has less than the amount or To would pass its limit; if adding to To fails, the amount goes back to From.",
            Transfer, badge: "GO");
    }
}
