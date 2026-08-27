using System;
using TMPro;
using UnityEngine;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// 可序列化的复用列表项视图；独立脚本文件确保 Unity 能生成稳定 MonoScript 引用。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReusableListItemView : MonoBehaviour
    {
        [SerializeField]
        private TMP_Text primaryLabel;

        [SerializeField]
        private TMP_Text secondaryLabel;

        public int BoundIndex { get; private set; } = -1;

        public void Configure(TMP_Text primary, TMP_Text secondary)
        {
            primaryLabel = primary != null ? primary : throw new ArgumentNullException(nameof(primary));
            secondaryLabel = secondary;
        }

        public void Bind(int index, ReusableListItemData data)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            if (primaryLabel == null)
            {
                throw new InvalidOperationException("复用列表 item 缺少主文本组件。");
            }

            BoundIndex = index;
            primaryLabel.text = data.PrimaryText;
            if (secondaryLabel != null)
            {
                secondaryLabel.text = data.SecondaryText;
            }
        }

        public void ClearBinding()
        {
            BoundIndex = -1;
            if (primaryLabel != null)
            {
                primaryLabel.text = string.Empty;
            }

            if (secondaryLabel != null)
            {
                secondaryLabel.text = string.Empty;
            }
        }
    }
}
