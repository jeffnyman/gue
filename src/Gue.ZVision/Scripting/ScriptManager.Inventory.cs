namespace Gue.ZVision.Scripting;

/// <summary>
/// The inventory, kept in the state table: a count and up to 49 items, the one in hand first.
/// ScummVM's <c>zvision/scripting/inventory.cpp</c>.
/// </summary>
internal sealed partial class ScriptManager
{
    public void InventoryAdd(short item)
    {
        int count = InventoryGetCount();
        if (count >= 49)
        {
            return;
        }

        if (count == 0)
        {
            // an empty item for cycling
            InventorySetItem(0, 0);
            InventorySetCount(1);
            count = 1;
        }

        for (int i = 0; i < count; i++)
        {
            if (InventoryGetItem(i) == item)
            {
                return;
            }
        }

        for (int i = count; i > 0; i--)
        {
            InventorySetItem(i, InventoryGetItem(i - 1));
        }

        InventorySetItem(0, item);
        SetStateValue(StateKey.InventoryItem, item);
        InventorySetCount(count + 1);
    }

    public void InventoryDrop(short item)
    {
        int count = InventoryGetCount();
        if (count == 0)
        {
            return;
        }

        int index = 0;
        while (index < count && InventoryGetItem(index) != item)
        {
            index++;
        }

        if (index == count)
        {
            return;
        }

        // close the gap and clear the last
        for (int i = index; i < count - 1; i++)
        {
            InventorySetItem(i, InventoryGetItem(i + 1));
        }

        InventorySetItem(count - 1, 0);
        InventorySetCount(InventoryGetCount() - 1);
        SetStateValue(StateKey.InventoryItem, InventoryGetItem(0));
    }

    public void InventoryCycle()
    {
        int count = InventoryGetCount();
        short current = InventoryGetItem(0);
        if (count > 1)
        {
            for (int i = 0; i < count - 1; i++)
            {
                InventorySetItem(i, InventoryGetItem(i + 1));
            }

            InventorySetItem(count - 1, current);
            SetStateValue(StateKey.InventoryItem, InventoryGetItem(0));
        }
    }

    // the count is an int8 in ScummVM
    private int InventoryGetCount() => (sbyte)GetStateValue(StateKey.InvCntSlot);

    private void InventorySetCount(int count) => SetStateValue(StateKey.InvCntSlot, (sbyte)count);

    private short InventoryGetItem(int id) => id is >= 0 and < 49 ? (short)GetStateValue(StateKey.Inv1Slot + (uint)id) : (short)-1;

    private void InventorySetItem(int id, short item)
    {
        if (id is >= 0 and < 49)
        {
            SetStateValue(StateKey.Inv1Slot + (uint)id, item);
        }
    }
}
