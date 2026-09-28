using UnityEngine;
using UnityEngine.UI;

namespace UILib
{
    internal class OneTimeHorizontalLayoutGroup : HorizontalLayoutGroup
    {
        protected override void OnEnable() // HS1: protected in Unity 5.3's UnityEngine.UI
        {
            base.OnEnable();
            if (Application.isEditor == false || Application.isPlaying)
                this.ExecuteDelayed(() => enabled = false, 3);
        }

        public void UpdateLayout() => enabled = true;
    }
}
