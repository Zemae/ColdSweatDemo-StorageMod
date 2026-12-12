using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColdSweatStorageMod {
    public class BackpackPager : MonoBehaviour {
        public const int SlotsPerPage = 48;
        public const int PageCount = 10;
        public static int CurrentPage = 0;

        private GameObject _hudGo;
        private readonly List<Image> _bgs = new List<Image>();
        private readonly List<TMP_Text> _labels = new List<TMP_Text>();

        public static int GetCurrentPage() {
            if (CurrentPage < 0) CurrentPage = 0;
            if (CurrentPage >= PageCount) CurrentPage = PageCount - 1;
            return CurrentPage;
        }

        public static void Setup(GameObject inventorySlotsParent, RectTransform playerInventoryPanel, RectTransform stashPageButtons, GameObject hudGo) {
            int totalSlots = SlotsPerPage * PageCount;

            if (inventorySlotsParent != null) {
                Transform tf = inventorySlotsParent.transform;
                if (tf.childCount > 0) {
                    GameObject tpl = tf.GetChild(0).gameObject;
                    Vector3 baseScale = tpl.transform.localScale;
                    while (tf.childCount < totalSlots) {
                        GameObject cloned = UnityEngine.Object.Instantiate(tpl, tf);
                        cloned.transform.localScale = baseScale;
                    }
                }

                ContentSizeFitter csf = inventorySlotsParent.GetComponent<ContentSizeFitter>();
                if (csf != null) {
                    UnityEngine.Object.Destroy(csf);
                }

                GridLayoutGroup grid = inventorySlotsParent.GetComponent<GridLayoutGroup>();
                if (grid != null) {
                    grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    grid.constraintCount = 6;
                    grid.padding.bottom = 0;
                }
            }

            if (playerInventoryPanel == null) return;
            Transform existing = playerInventoryPanel.Find("Backpack Pages");
            if (existing != null) return;

            GameObject bar = new GameObject("Backpack Pages", typeof(RectTransform), typeof(GridLayoutGroup));
            bar.transform.SetParent(playerInventoryPanel, false);

            RectTransform rt = bar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-8f, -485f);
            rt.sizeDelta = new Vector2(96f, 240f);

            GridLayoutGroup btnGrid = bar.GetComponent<GridLayoutGroup>();
            btnGrid.cellSize = new Vector2(44f, 44f);
            btnGrid.spacing = new Vector2(4f, 4f);
            btnGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            btnGrid.constraintCount = 2;
            btnGrid.childAlignment = TextAnchor.UpperRight;

            BackpackPager pager = bar.AddComponent<BackpackPager>();
            pager._hudGo = hudGo;

            GameObject btnTpl = null;
            if (stashPageButtons != null && stashPageButtons.childCount > 0) {
                btnTpl = stashPageButtons.GetChild(0).gameObject;
            }

            for (int p = 0; p < PageCount; p++) {
                GameObject btnGo = ClonePageButton(btnTpl, bar.transform, "BackpackPage_" + (p + 1), (p + 1).ToString());
                Button btn = btnGo.GetComponent<Button>();
                if (btn != null) {
                    btn.onClick = new Button.ButtonClickedEvent();
                    int pageIndex = p;
                    btn.onClick.AddListener(delegate { pager.SelectPage(pageIndex); });
                }
                pager._bgs.Add(btnGo.GetComponent<Image>());
                pager._labels.Add(btnGo.GetComponentInChildren<TMP_Text>(true));
            }

            pager.RefreshVisuals();
        }

        internal static GameObject ClonePageButton(GameObject btnTpl, Transform parent, string name, string text) {
            GameObject btnGo;
            if (btnTpl != null) {
                btnGo = UnityEngine.Object.Instantiate(btnTpl, parent);
            } else {
                btnGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
                btnGo.transform.SetParent(parent, false);
                GameObject txtGo = new GameObject("Text (TMP)", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(btnGo.transform, false);
                RectTransform trt = txtGo.GetComponent<RectTransform>();
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.sizeDelta = Vector2.zero;
            }
            btnGo.name = name;
            btnGo.SetActive(true);
            TMP_Text label = btnGo.GetComponentInChildren<TMP_Text>(true);
            if (label != null) {
                label.text = text;
                label.fontSizeMax = 24f;
                label.enableAutoSizing = true;
            }
            return btnGo;
        }

        public void SelectPage(int page) {
            if (page < 0) page = 0;
            if (page >= PageCount) page = PageCount - 1;
            CurrentPage = page;
            RefreshVisuals();
            if (_hudGo != null) {
                _hudGo.SendMessage("SetInventoryPage", CurrentPage, SendMessageOptions.DontRequireReceiver);
            }
        }

        public void RefreshVisuals() {
            for (int i = 0; i < _labels.Count; i++) {
                bool active = (i == CurrentPage);
                if (_labels[i] != null) {
                    _labels[i].color = active ? new Color(1f, 0.85f, 0.2f, 1f) : new Color(0.75f, 0.75f, 0.75f, 1f);
                    _labels[i].fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                }
                if (_bgs[i] != null) {
                    _bgs[i].color = active ? new Color(0.25f, 0.25f, 0.25f, 1f) : new Color(0.05f, 0.05f, 0.05f, 0.9f);
                }
            }
        }
    }

    public class StashPager : MonoBehaviour {
        public const int PagesPerGroup = 20;
        public const int MaxStashPages = 100;

        private static StashPager _instance;
        private Component _stashComp;
        private int _totalPages = MaxStashPages;
        private int _currentPage = 0;
        private int _currentGroup = 0;

        private Button _prevBtn;
        private Button _nextBtn;
        private TMP_Text _prevLabel;
        private TMP_Text _nextLabel;
        private readonly List<GameObject> _slotButtons = new List<GameObject>();
        private readonly List<Button> _buttons = new List<Button>();
        private readonly List<Image> _bgs = new List<Image>();
        private readonly List<TMP_Text> _labels = new List<TMP_Text>();

        public static void OnEnableStashPages(Component stashComp, List<GameObject> origButtons, int totalPages) {
            if (origButtons == null || origButtons.Count == 0) return;
            Transform container = origButtons[0].transform.parent;
            if (container == null) return;

            StashPager pager = container.GetComponent<StashPager>();
            if (pager == null) {
                pager = container.gameObject.AddComponent<StashPager>();
                pager.InitializeUI(container, origButtons);
            }
            _instance = pager;
            pager._stashComp = stashComp;
            pager._totalPages = Mathf.Max(1, totalPages);
            pager.RefreshGroupButtons();
        }

        public static void OnPageShown(int pageNumber) {
            if (_instance == null) return;
            _instance._currentPage = pageNumber;
            int targetGroup = pageNumber / PagesPerGroup;
            if (targetGroup != _instance._currentGroup) {
                _instance._currentGroup = targetGroup;
            }
            _instance.RefreshGroupButtons();
        }

        private void InitializeUI(Transform container, List<GameObject> origButtons) {
            RectTransform rt = container.GetComponent<RectTransform>();
            if (rt != null) {
                rt.anchorMin = new Vector2(1f, 0.5f);
                rt.anchorMax = new Vector2(1f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = new Vector2(10f, 0f);
                rt.sizeDelta = new Vector2(100f, 560f);
            }

            GridLayoutGroup grid = container.GetComponent<GridLayoutGroup>();
            if (grid == null) grid = container.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(46f, 46f);
            grid.spacing = new Vector2(4f, 4f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            grid.childAlignment = TextAnchor.UpperLeft;
            grid.padding = new RectOffset(0, 0, 0, 0);

            GameObject tpl = origButtons[0];

            // Create Prev / Next group buttons at top (first 2 cells of 2-column grid)
            GameObject prevGo = BackpackPager.ClonePageButton(tpl, container, "StashGroupPrev", "<");
            GameObject nextGo = BackpackPager.ClonePageButton(tpl, container, "StashGroupNext", ">");
            prevGo.transform.SetSiblingIndex(0);
            nextGo.transform.SetSiblingIndex(1);

            _prevBtn = prevGo.GetComponent<Button>();
            _nextBtn = nextGo.GetComponent<Button>();
            _prevLabel = prevGo.GetComponentInChildren<TMP_Text>(true);
            _nextLabel = nextGo.GetComponentInChildren<TMP_Text>(true);
            if (_prevBtn != null) {
                _prevBtn.onClick = new Button.ButtonClickedEvent();
                _prevBtn.onClick.AddListener(delegate { ChangeGroup(-1); });
            }
            if (_nextBtn != null) {
                _nextBtn.onClick = new Button.ButtonClickedEvent();
                _nextBtn.onClick.AddListener(delegate { ChangeGroup(1); });
            }

            // Collect 20 page buttons (16 original + 4 cloned)
            for (int i = 0; i < origButtons.Count && _slotButtons.Count < PagesPerGroup; i++) {
                _slotButtons.Add(origButtons[i]);
            }
            while (_slotButtons.Count < PagesPerGroup) {
                GameObject extra = BackpackPager.ClonePageButton(tpl, container, "StashPageExtra_" + (_slotButtons.Count + 1), (_slotButtons.Count + 1).ToString());
                _slotButtons.Add(extra);
            }

            for (int i = 0; i < _slotButtons.Count; i++) {
                GameObject bgo = _slotButtons[i];
                bgo.transform.SetSiblingIndex(i + 2);
                Button btn = bgo.GetComponent<Button>();
                if (btn != null) {
                    btn.onClick = new Button.ButtonClickedEvent();
                    int slotIdx = i;
                    btn.onClick.AddListener(delegate { ClickSlot(slotIdx); });
                }
                _buttons.Add(btn);
                _bgs.Add(bgo.GetComponent<Image>());
                _labels.Add(bgo.GetComponentInChildren<TMP_Text>(true));
            }
        }

        private void ChangeGroup(int delta) {
            int maxGroup = Mathf.Max(0, (_totalPages - 1) / PagesPerGroup);
            _currentGroup = Mathf.Clamp(_currentGroup + delta, 0, maxGroup);
            RefreshGroupButtons();
        }

        private void ClickSlot(int slotIdx) {
            int targetPage = _currentGroup * PagesPerGroup + slotIdx;
            if (targetPage >= 0 && targetPage < _totalPages && _stashComp != null) {
                _stashComp.SendMessage("ShowPage", targetPage, SendMessageOptions.DontRequireReceiver);
            }
        }

        private void RefreshGroupButtons() {
            int maxGroup = Mathf.Max(0, (_totalPages - 1) / PagesPerGroup);
            _currentGroup = Mathf.Clamp(_currentGroup, 0, maxGroup);

            if (_prevLabel != null) {
                _prevLabel.color = (_currentGroup > 0) ? Color.white : new Color(0.4f, 0.4f, 0.4f, 1f);
            }
            if (_nextLabel != null) {
                _nextLabel.color = (_currentGroup < maxGroup) ? Color.white : new Color(0.4f, 0.4f, 0.4f, 1f);
            }

            int startPage = _currentGroup * PagesPerGroup;
            for (int i = 0; i < _slotButtons.Count; i++) {
                int pageIdx = startPage + i;
                bool valid = pageIdx < _totalPages;
                _slotButtons[i].SetActive(valid);
                if (!valid) continue;

                bool isCurr = (pageIdx == _currentPage);
                if (_labels[i] != null) {
                    _labels[i].text = (pageIdx + 1).ToString();
                    _labels[i].color = isCurr ? new Color(1f, 0.85f, 0.2f, 1f) : new Color(0.8f, 0.8f, 0.8f, 1f);
                    _labels[i].fontStyle = isCurr ? FontStyles.Bold : FontStyles.Normal;
                }
                if (_bgs[i] != null) {
                    _bgs[i].color = isCurr ? new Color(0.25f, 0.25f, 0.25f, 1f) : new Color(0.05f, 0.05f, 0.05f, 0.9f);
                }
            }
        }
    }
}
