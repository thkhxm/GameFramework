using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Presentation.Animation;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.U2D.Animation;
using UnityEngine.UI;

namespace TGF.Game.Tests.PlayMode.Stage4
{
    public sealed class PresentationLifecyclePlayModeTests
    {
        [UnityTest]
        public IEnumerator 内置Tween取消后应终止且释放owner() => UniTask.ToCoroutine(async () =>
        {
            var target = new GameObject("TweenTarget", typeof(RectTransform), typeof(CanvasGroup));
            var tween = new BuiltInPresentationTweenService();
            var transitions = new BuiltInViewTransitionService(tween, 1f, 1f);
            var cancellation = new CancellationTokenSource();
            UniTask operation = transitions.PlayOpenAsync(target.GetComponent<RectTransform>(), cancellation.Token);
            await UniTask.Yield();
            cancellation.Cancel();

            bool cancelled = false;
            try
            {
                await operation;
            }
            catch (System.OperationCanceledException)
            {
                cancelled = true;
            }

            Assert.That(cancelled, Is.True);
            transitions.Release(target.GetComponent<RectTransform>());
            tween.Dispose();
            cancellation.Dispose();
            Object.Destroy(target);
            await UniTask.Yield();
        });

        [UnityTest]
        public IEnumerator 复用列表刷新和滚动不得增加实例数() => UniTask.ToCoroutine(async () =>
        {
            var canvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            var scrollObject = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect), typeof(ReusableListView));
            scrollObject.transform.SetParent(canvasObject.transform, false);
            RectTransform scrollRectTransform = scrollObject.GetComponent<RectTransform>();
            scrollRectTransform.sizeDelta = new Vector2(600f, 360f);
            var viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
            viewportObject.transform.SetParent(scrollObject.transform, false);
            RectTransform viewport = viewportObject.GetComponent<RectTransform>();
            viewport.sizeDelta = new Vector2(600f, 360f);
            var contentObject = new GameObject("Content", typeof(RectTransform));
            contentObject.transform.SetParent(viewport, false);
            RectTransform content = contentObject.GetComponent<RectTransform>();
            content.anchorMin = content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 1f);
            var templateObject = new GameObject("Template", typeof(RectTransform), typeof(ReusableListItemView));
            templateObject.transform.SetParent(content, false);
            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(templateObject.transform, false);
            ReusableListItemView template = templateObject.GetComponent<ReusableListItemView>();
            template.Configure(labelObject.GetComponent<TMP_Text>(), null);

            ScrollRect scrollRect = scrollObject.GetComponent<ScrollRect>();
            scrollRect.viewport = viewport;
            scrollRect.content = content;
            scrollRect.horizontal = false;
            ReusableListView list = scrollObject.GetComponent<ReusableListView>();
            list.Configure(scrollRect, content, template, 60f, 2);
            Canvas.ForceUpdateCanvases();
            var source = new ListSource(100);
            list.SetDataSource(source);
            int initialPool = list.PoolSize;
            Assert.That(initialPool, Is.InRange(1, 16));

            source.CountValue = 140;
            list.Refresh();
            content.anchoredPosition = new Vector2(0f, 1200f);
            list.Refresh();

            Assert.That(list.PoolSize, Is.EqualTo(initialPool));
            Assert.That(list.FirstVisibleIndex, Is.GreaterThan(0));
            Object.Destroy(canvasObject);
            await UniTask.Yield();
        });

        [UnityTest]
        public IEnumerator 角色动画回池必须关闭Animator与SpriteSkin() => UniTask.ToCoroutine(async () =>
        {
            var actor = new GameObject(
                "Actor",
                typeof(Animator),
                typeof(SpriteRenderer),
                typeof(SpriteSkin),
                typeof(CharacterAnimationView));
            CharacterAnimationView view = actor.GetComponent<CharacterAnimationView>();
            SpriteSkin skin = actor.GetComponent<SpriteSkin>();
            view.Configure("actor.test", actor.GetComponent<Animator>(), new[] { skin });
            var service = new CharacterAnimationService();
            service.Register(view);
            service.Acquire(new AnimationActorId("actor.test"), false);

            Assert.That(actor.GetComponent<Animator>().enabled, Is.True);
            Assert.That(skin.enabled, Is.True);
            service.Recycle(new AnimationActorId("actor.test"));
            Assert.That(actor.activeSelf, Is.False);
            Assert.That(actor.GetComponent<Animator>().enabled, Is.False);
            Assert.That(skin.enabled, Is.False);

            service.Dispose();
            Object.Destroy(actor);
            await UniTask.Yield();
        });

        private sealed class ListSource : IReusableListDataSource
        {
            public ListSource(int count)
            {
                CountValue = count;
            }

            public int CountValue { get; set; }

            public int Count => CountValue;

            public ReusableListItemData GetItem(int index)
            {
                return new ReusableListItemData($"Item {index}", string.Empty);
            }
        }
    }
}
