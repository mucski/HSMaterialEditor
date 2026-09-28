using System;
using System.Collections.Generic;

namespace HSMaterialEditor
{
    /// <summary>
    /// HS1 characters show one material under several entries: a top carries its own copy of the body mesh with the
    /// body's material, so cf_m_body appears under Body and under the top. An edit is saved under the entry it was made
    /// from; looking it up (or resetting it) from the other entry found nothing. Resolve keeps an entry's own edit, and
    /// otherwise moves the lookup to the entry that holds an edit of the same material + property - only if that
    /// entry's object really uses the very same material instance, so equally named materials elsewhere never match.
    /// No Unity types here (unit-tested); object types are passed as ints.
    /// </summary>
    internal static class HS1EditOwner
    {
        public static bool Resolve<T>(IEnumerable<T> edits, Func<T, bool> sameEdit, Func<T, int> typeOf, Func<T, int> slotOf,
                                      int type, int slot, Func<int, int, bool> usesMaterial, out int resolvedType, out int resolvedSlot)
        {
            resolvedType = type;
            resolvedSlot = slot;
            foreach (T e in edits)
                if (sameEdit(e) && typeOf(e) == type && slotOf(e) == slot)
                    return false; // the entry's own edit wins
            foreach (T e in edits)
            {
                if (!sameEdit(e)) continue;
                int t = typeOf(e), s = slotOf(e);
                if (t == type && s == slot) continue;
                if (!usesMaterial(t, s)) continue;
                resolvedType = t;
                resolvedSlot = s;
                return true;
            }
            return false;
        }
    }
}
