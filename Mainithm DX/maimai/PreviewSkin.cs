using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;

namespace Mainithm.Maimai
{
    // Every page, including the defaults, comes from the same renderer as the
    // Editor. The game owns the chain, its animation and all interaction.
    internal sealed class PreviewCard
    {
        private const int Width = Bridge.MaiSide, Height = Bridge.MaiSide;
        private static readonly List<PreviewCard> Styled = new List<PreviewCard>(2);
        private static byte[] buffer;
        public readonly MenuCardObject Card;
        private readonly RawImage artwork;
        private Texture2D texture;
        private int lastTrack, revision, slot = -1, failedRevision, failedSlot = -1;
        private int offsetX, offsetY, percent;
        private float lastSide = -1;
        private Vector3 lastScale;

        public PreviewCard(MenuCardObject card)
        {
            Card = card;
            var obj = new GameObject("Mainithm Artwork", typeof(RectTransform), typeof(CanvasRenderer));
            obj.SetActive(false);
            obj.transform.SetParent(card.transform, false);
            obj.layer = card.gameObject.layer;
            artwork = obj.AddComponent<RawImage>();
            artwork.raycastTarget = false;
        }

        internal static int SkinSlot(bool selected, bool confirmed, int stage, bool guest)
        {
            if (!selected) return 0;
            if (guest) return confirmed ? stage == 2 ? 5 : 6 : 7;
            if (stage == 5) return 4;
            if (!confirmed) return 1;
            return stage == 3 ? 3 : 2;
        }

        internal bool Show(bool selected, bool confirmed, int id=0)
        {
            var pipe = TrackGate.Pipe;
            if (pipe == null || !pipe.Live) return false;
            if (id>0) lastTrack=id; else id=lastTrack;
            int stage = pipe[Bridge.Stage];
            bool guest = pipe[Bridge.Owner] == 0 && stage >= 2 && stage <= 4;
            // A known unavailable track must already be gray in the side
            // position. Incoming invitations and existing rooms take priority.
            if (!guest && !confirmed && pipe[Bridge.Room]==0 && id>0) {
                int policy=TrackPolicy.Slot(id);
                if(policy!=1) return ApplySkin(policy);
                if(stage==5 && pipe[Bridge.CutId]!=0) stage=1;
            }
            return ApplySkin(SkinSlot(selected, confirmed, stage, guest));
        }

        // The 1.70 carousel uses a common Y for its chain roots. Interpolate
        // between the measured center (540,565) and side (216,580) using the
        // chain position itself, including reversals during a scroll. Undo the
        // parent scale once so user offsets remain in 1080x1080 canvas pixels.
        private void Place()
        {
            var parent = Card.transform;
            var scale = parent.localScale;
            if (scale.x <= .001f || scale.y <= .001f) return;
            float side = Mathf.Clamp01(Mathf.Abs(parent.localPosition.x) / 324f);
            if (lastSide == side && scale == lastScale) return;
            lastSide = side;
            lastScale = scale;
            float zoom = Mathf.Lerp(1f, .735f, side) * percent * .01f;
            var rect = artwork.rectTransform;
            rect.sizeDelta = new Vector2(Width * zoom / scale.x, Height * zoom / scale.y);
            rect.anchoredPosition = new Vector2(offsetX / scale.x, -(offsetY + 15f * side) / scale.y);
        }

        // LateUpdate follows the native scroll even while input is locked.
        // Change textures on a new publication even when the slot is unchanged.
        internal static void CheckSkins()
        {
            if (Styled.Count == 0) return;
            var pipe = TrackGate.Pipe;
            int version = pipe != null && pipe.Live ? pipe.MaiRevision : 0;
            for (int i = Styled.Count - 1; i >= 0; --i)
            {
                var item = Styled[i];
                if (!item.Card || !item.artwork || !item.texture || version == 0 ||
                    (item.revision != version && !item.ApplySkin(item.slot)))
                {
                    item.ReleaseSkin();
                    continue;
                }
                item.Place();
            }
        }

        internal static void ReleaseSkins()
        {
            while (Styled.Count != 0) Styled[Styled.Count - 1].ReleaseSkin();
            buffer = null;
        }

        internal void ReleaseSkin()
        {
            slot = -1;
            revision = 0;
            Styled.Remove(this);
            if (artwork)
            {
                artwork.texture = null;
                artwork.gameObject.SetActive(false);
            }
            if (texture) UnityEngine.Object.Destroy(texture);
            texture = null;
        }

        private bool ApplySkin(int state)
        {
            var pipe = TrackGate.Pipe;
            int version = pipe != null && pipe.Live ? pipe.MaiRevision : 0;
            if (version == 0 || !artwork) return false;
            bool same = state == slot && texture;
            // Keep a complete previous frame visible while the launcher writes.
            if ((version & 1) != 0) return same;
            if (same && revision == version) return true;
            if (failedRevision == version && failedSlot == state) return false;
            try
            {
                if (buffer == null) buffer = new byte[Bridge.MaiBytes];
                int x, y, scale;
                if (!pipe.ReadMai(version, state, buffer, out x, out y, out scale))
                {
                    if (pipe.MaiRevision != version) return same;
                    throw new InvalidOperationException("Card page unavailable");
                }
                if (!texture)
                {
                    texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                }
                // The launcher supplies bottom-up RGBA pixels. Reuse one
                // readable texture per active player for all eight states.
                texture.LoadRawTextureData(buffer);
                texture.Apply(false, false);
                offsetX = x;
                offsetY = y;
                percent = scale;
                lastSide = -1;
                Place();
                artwork.texture = texture;
                artwork.gameObject.SetActive(true);
                if (!Styled.Contains(this)) Styled.Add(this);
                revision = version;
                slot = state;
                return true;
            }
            catch (Exception ex)
            {
                failedRevision = version;
                failedSlot = state;
                ReleaseSkin();
                MelonLogger.Warning("[Mainithm] Disabled mai." + state + " " + ex.Message);
                return false;
            }
        }
    }
}
