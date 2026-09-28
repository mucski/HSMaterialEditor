using System;
using System.Collections.Generic;
using System.Reflection;
using Harmony;

namespace HSMaterialEditor
{
    // HarmonyX's Harmony.CreateAndPatchAll(typeof(X)) applies [HarmonyPatch] attributes placed on
    // individual methods; Harmony 1.2's PatchAll only looks at class-level attributes. This applies
    // upstream's method-level [HarmonyPrefix/Postfix, HarmonyPatch(type, name[, args])] patches
    // with Harmony 1.2. Several [HarmonyPatch] on one method = several targets, as in HarmonyX.
    internal static class HarmonyCompat
    {
        public static void PatchMethodAttributes(HarmonyInstance harmony, Type patchClass)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            foreach (MethodInfo patch in patchClass.GetMethods(all))
            {
                bool prefix = patch.GetCustomAttributes(typeof(HarmonyPrefix), false).Length > 0;
                bool postfix = patch.GetCustomAttributes(typeof(HarmonyPostfix), false).Length > 0;
                if (!prefix && !postfix) continue;

                foreach (MethodBase target in Targets(patch))
                {
                    try
                    {
                        harmony.Patch(target,
                            prefix ? new HarmonyMethod(patch) : null,
                            postfix ? new HarmonyMethod(patch) : null);
                    }
                    catch (Exception e)
                    {
                        Log.Write("HarmonyCompat: failed to patch " + target.DeclaringType + "." + target.Name + " with " + patch.Name + ": " + e);
                    }
                }
            }
        }

        private static IEnumerable<MethodBase> Targets(MethodInfo patch)
        {
            object[] attrs = patch.GetCustomAttributes(typeof(HarmonyPatch), false);
            foreach (HarmonyPatch attr in attrs)
            {
                HarmonyMethod info = attr.info;
                if (info.declaringType == null || info.methodName == null)
                {
                    Log.Write("HarmonyCompat: incomplete [HarmonyPatch] on " + patch.Name + " - skipped.");
                    continue;
                }
                MethodInfo target = AccessTools.Method(info.declaringType, info.methodName, info.argumentTypes);
                if (target == null)
                    Log.Write("HarmonyCompat: target " + info.declaringType + "." + info.methodName + " not found for " + patch.Name);
                else
                    yield return target;
            }
        }
    }
}
