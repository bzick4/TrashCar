using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using DG.Tweening;

namespace JunkRace
{
    sealed partial class OpenWorldEntry
    {
        readonly List<InputAction> pitKeys = new();
        RectTransform pitPage, invitation, racePanel;
        UiText raceText, inviteText;
        Ui.UiButton pitButton;
        int selectedStop = -1, option, lastInvite, boardToken, activeToken;
        string pageState;
        float resultUntil, hudStart, countdownAt, nextRanking;
        int hudToken, countdownDigit = -1;
        UiPainter pitHud;
        readonly List<RaceTimer.Racer> standings = new();
        readonly List<(PitDriver driver, float distance)> order = new();
        PitGuide guide;
        PitRace Lobby => _Activities.Lobby;
        PitCourses Courses => _Activities.Courses;
        static readonly string[] Levels = { "Лёгкая", "Средняя", "Сложная" };

        void BuildPitUi(RectTransform panel)
        {
            pitPage = Page(panel, "Пит-стоп");
            if (Courses.Stops.Count == 0) return;
            _Map.PitSelected = index => OpenPit(0, index);
            guide = new PitGuide(_Activities.Island, Courses);
            var canvas = Ui.Canvas("Заезд", 9, transform);
            RectTransform Card(string title, Vector2 anchor, Vector2 offset, Vector2 size)
            {
                var img = Ui.Image(title, canvas, null, new Color(.1f, .07f, .055f, .88f));
                img.raycastTarget = false;
                var r = img.rectTransform;
                r.anchorMin = r.anchorMax = r.pivot = anchor;
                r.anchoredPosition = offset;
                r.sizeDelta = size;
                Ui.Column(r, 6, new RectOffset(12, 12, 8, 8), TextAnchor.MiddleCenter);
                return r;
            }
            racePanel = Card("Трасса", new Vector2(.5f, 1), new Vector2(0, -74), new Vector2(770, 116));
            raceText = Ui.Label(racePanel, "", 26, Ui.Cream, true, TextAnchor.MiddleCenter);
            raceText.supportRichText = false;
            racePanel.gameObject.SetActive(false);
            var holder = Ui.Node("Организация", canvas);
            holder.anchorMin = holder.anchorMax = new Vector2(.5f, .21f);
            holder.sizeDelta = new Vector2(460, 90);
            Ui.Column(holder, 0, null, TextAnchor.MiddleCenter);
            pitButton = Ui.Button(holder, "Пит-стоп", null, Ui.Small, () => OpenPit(option / 3), 450);
            holder.gameObject.SetActive(false);
            invitation = Card("Приглашение", new Vector2(1, 0), new Vector2(-28, 330), new Vector2(555, 182));
            inviteText = Ui.Label(invitation, "", 23, Ui.Cream, true, TextAnchor.MiddleCenter);
            inviteText.supportRichText = false;
            var row = Ui.Node("Ответ", invitation);
            Ui.Row(row, 8);
            Ui.Button(row, "[Y] Еду", null, Ui.Small, () => Reply(true), 248);
            Ui.Button(row, "[N] Нет", null, Ui.Small, () => Reply(false), 248);
            invitation.gameObject.SetActive(false);
            void Bind(string key, System.Action action)
            {
                var input = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/" + key);
                input.performed += _ => { if (!GameLoading.Active && !MenuOpen) action(); };
                input.Enable();
                pitKeys.Add(input);
            }
            Bind("y", () => Reply(true));
            Bind("n", () => Reply(false));
            Bind("e", () => { if (holder.gameObject.activeInHierarchy) OpenPit(option / 3); });
            StartCoroutine(PitHud(holder));
        }

        void Reply(bool yes)
        {
            if (Lobby == null || !Lobby.Invited.Contains(World.LocalId)) return;
            _Sync.Pit(yes ? PitCommand.Join : PitCommand.Decline, Lobby.Token);
        }

        void OpenPit(int mode, int index = -1)
        {
            if (World.Local == null) return;
            selectedStop = Lobby?.Stop ?? (index >= 0 ? index : _Activities.Closest(OpenWorldActivities.Position(World.Local)));
            option = Lobby?.Option ?? mode * 3;
            if (!MenuOpen) SetMenu(true);
            ShowPage(pitPage);
            DrawPitPage();
        }

        string Description(int stop, int choice)
        {
            var route = Courses.Stops[stop].Options[choice];
            if (route == null) return "Нет маршрута";
            int laps = choice < 3 ? 1 : choice - 1;
            return $"{OpenWorldActivities.Names[choice / 3]} · {Levels[choice % 3]} · {route.Length / 1000:F2} км × {laps} · всего {route.Length * laps / 1000:F2} км";
        }

        string PageState()
        {
            var l = Lobby;
            if (l == null) return _Activities.CanEnter(selectedStop, World.Local) ? "ready" : "away";
            string key = $"{l.Token}/{l.Started}/{l.Invited.Count}";
            foreach (var d in l.Drivers) key += $" {d.Id}:{d.Ready}:{d.Out}:{d.Time}";
            return key;
        }

        void DrawPitPage()
        {
            pageState = PageState();
            for (int i = pitPage.childCount - 1; i >= 0; i--)
            {
                var old = pitPage.GetChild(i).gameObject;
                old.SetActive(false);
                Destroy(old);
            }
            var l = Lobby;
            var id = World.LocalId;
            Ui.Header(pitPage, $"Пит-стоп №{selectedStop + 1}");
            if (l == null)
            {
                var row = Ui.Node("Формат", pitPage);
                Ui.Row(row, 10);
                for (int i = 0; i < 2; i++)
                {
                    int mode = i;
                    Ui.Button(row, OpenWorldActivities.Names[i], null, Ui.Small, () => { option = mode * 3; DrawPitPage(); }, 300);
                }
                var levels = Ui.Node("Сложность", pitPage);
                Ui.Row(levels, 8);
                for (int i = 0; i < 3; i++)
                {
                    int choice = option / 3 * 3 + i;
                    Ui.Button(levels, Levels[i], null, Ui.Small, () => { option = choice; DrawPitPage(); }, 270).Interactable =
                        Courses.Stops[selectedStop].Options[choice] != null;
                }
                var course = Courses.Stops[selectedStop].Options[option];
                _Map.Guide(selectedStop, course);
                Ui.Body(pitPage, Description(selectedStop, option));
                Ui.Size(Ui.Raw("Схема", pitPage, _Map.Preview), 394, 394);
                if (_Activities.CanEnter(selectedStop, World.Local))
                    Ui.Button(pitPage, "Подтвердить выбор", null, Ui.Big, () => _Sync.Pit(PitCommand.Create, 0, selectedStop, option), 540).Interactable = course != null;
                else
                {
                    Ui.Hint(pitPage, "Подъедьте на машине с мотором, колёсами и рулём. Жёлтая метка показывает пит-стоп.");
                    Ui.Button(pitPage, "Показать цель", null, Ui.Small, () => SetMenu(false), 460);
                }
            }
            else
            {
                int token = l.Token;
                Ui.Body(pitPage, Description(l.Stop, l.Option));
                bool owner = l.Owner == id;
                bool ready = l.Invited.Count == 0;
                if (!l.Started && l.Invited.Count > 0) Ui.Hint(pitPage, $"Ждём ответы · {l.Invited.Count} (до 15 секунд)");
                foreach (var d in l.Drivers)
                {
                    ready &= d.Ready;
                    var row = Ui.Node("Участник", pitPage);
                    Ui.Row(row, 12);
                    string status = l.Started ? (d.Out ? "Выбыл" : d.Time > 0 ? "Финиш" : "В гонке") : d.Ready ? "Готов" : "В пути";
                    var name = Ui.Body(row, $"{Short(d.Name)} · {status}");
                    name.supportRichText = false;
                    if (!l.Started && owner && d.Id != id)
                        Ui.Button(row, "Исключить", null, Ui.Small, () => _Sync.Pit(PitCommand.Kick, token, target: d.Id), 290);
                }
                if (!l.Started && owner)
                    Ui.Button(pitPage, "Начать гонку", null, Ui.Big, () => _Sync.Pit(PitCommand.Start, token), 460).Interactable = ready;
                if (l.Invited.Contains(id))
                {
                    Ui.Button(pitPage, "Принять приглашение", null, Ui.Small, () => Reply(true), 520);
                    Ui.Button(pitPage, "Отказаться", null, Ui.Small, () => Reply(false), 350);
                }
                else if (l.Find(id) != null)
                    Ui.Button(pitPage, owner && !l.Started ? "Отменить гонку" : "Выйти из заезда", null, Ui.Small, () => { _Sync.Pit(PitCommand.Leave, token); SetMenu(false); }, 440);
                else Ui.Hint(pitPage, "Сейчас идёт другой заезд.");
            }
            if (l == null) Ui.Button(pitPage, "Снять цель", null, Ui.Small, () => { selectedStop = -1; SetMenu(false); }, 435);
            Ui.Button(pitPage, "Вернуться в мир", "back", Ui.Small, () => SetMenu(false), 435);
        }

        static string Short(string name) => name?.Length > 18 ? name.Substring(0, 18) : name;

        IEnumerator PitHud(RectTransform holder)
        {
            var wait = new WaitForSecondsRealtime(.12f);
            int joined = 0;
            string results = null;
            float removedUntil = 0;
            int previousGate = 0;
            while (true)
            {
                yield return wait;
                if (World.Local == null || GameLoading.Active) continue;
                var l = Lobby;
                var id = World.LocalId;
                var me = l?.Find(id);
                if (joined != 0 && (l == null || l.Token != joined || me == null || me.Out))
                {
                    if (l != null && l.Token == joined && me == null && !l.Started) removedUntil = Time.unscaledTime + 4;
                    if (MenuOpen && pitPage.gameObject.activeSelf) SetMenu(false);
                    joined = 0;
                    selectedStop = -1;
                }
                if (me != null && !me.Out) joined = l.Token;
                bool invited = l != null && l.Invited.Contains(id);
                invitation.gameObject.SetActive(invited && !MenuOpen);
                if (invited && lastInvite != l.Token)
                {
                    lastInvite = l.Token;
                    inviteText.text = $"{Short(l.Find(l.Owner).Name)} приглашает · {OpenWorldActivities.Names[l.Option / 3]}\n{Levels[l.Option % 3]} · {l.Laps} кр. · ответ за 15 с";
                    invitation.localScale = Vector3.one * .85f;
                    DOTween.To(() => invitation.localScale.x, v => invitation.localScale = Vector3.one * v, 1, .23f).SetLink(invitation.gameObject);
                }
                if (l?.Started == true && me != null && activeToken != l.Token && !me.Out && me.Time == 0 && MenuOpen)
                    SetMenu(false);
                if (MenuOpen && pitPage.gameObject.activeSelf)
                {
                    if (selectedStop < 0) SetMenu(false);
                    else if (pageState != PageState()) DrawPitPage();
                }
                var pos = OpenWorldActivities.Position(World.Local);
                int near = _Activities.Closest(pos);
                bool here = _Activities.At(near, World.Local);
                holder.gameObject.SetActive(!MenuOpen && (l == null ? here : me != null && !l.Started));
                if (holder.gameObject.activeSelf)
                {
                    string caption = (TouchControls.TouchMode ? "" : "[E] ") + (l == null ? $"Пит-стоп №{near + 1}" : "Участники заезда");
                    if (pitButton.Text.text != caption) pitButton.Text.text = caption;
                }
                string text = null;
                var board = _Activities.ResultsBoard;
                if (board != null && board.Token != boardToken)
                {
                    boardToken = board.Token;
                    if (board.Find(id) != null && joined == 0 && activeToken == board.Token)
                    {
                        resultUntil = Time.unscaledTime + 10;
                        results = "Итоги";
                        int rank = 0;
                        foreach (var d in board.Drivers)
                        {
                            string name = Short(d.Name) ?? "Игрок";
                            if (name.Length > 10) name = name.Substring(0, 10);
                            results += (rank++ == 1 ? "\n" : "   ") + rank + ". " + name + " " + (d.Time > 0 ? $"{d.Time:F1} с" : "сход");
                        }
                    }
                }
                if (l != null && me != null && !me.Out)
                {
                    selectedStop = l.Stop;
                    if (!l.Started) text = me.Ready ? (l.Owner == id ? "Откройте список участников для старта" : "На старте · ждём организатора") :
                        _Activities.At(l.Stop, World.Local) ? "Проверьте колёса, двигатель и руль" : DistanceToPit(pos);
                    else if (l.Countdown > 0)
                    {
                        _Map.Guide(l.Stop, _Activities.Course, 1);
                        guide.Show(_Activities.Course, 1, pos, World.Local.Driving, l.Laps == 1);
                        text = Description(l.Stop, l.Option);
                    }
                    else if (me.Time > 0) text = $"Финиш · {me.Time:F1} с · ждём остальных";
                    else
                    {
                        if (activeToken != l.Token) { activeToken = l.Token; previousGate = 1; }
                        if (previousGate != me.Next)
                        {
                            previousGate = me.Next;
                            guide.Signal();
                        }
                        text = RaceInfo(l, me, pos);
                    }
                }
                else if (board != null && Time.unscaledTime < resultUntil)
                {
                    text = results;
                }
                else if (Time.unscaledTime < removedUntil) text = "Вы больше не участвуете в заезде";
                else if (selectedStop >= 0 && !_Activities.At(selectedStop, World.Local)) text = DistanceToPit(pos);
                else if (!MenuOpen) selectedStop = -1;
                bool racing = me != null && !me.Out && l.Started && me.Time == 0;
                if (!racing)
                {
                    guide.Hide();
                    if (!MenuOpen || !pitPage.gameObject.activeSelf) _Map.Guide(selectedStop);
                }
                racePanel.gameObject.SetActive(!MenuOpen && text != null);
                if (text != null && raceText.text != text) raceText.text = text;
            }
        }

        string DistanceToPit(Vector3 p)
        {
            var delta = Courses.Stops[selectedStop].Position - p;
            if (Camera.main == null) return "";
            float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up), Vector3.ProjectOnPlane(delta, Vector3.up), Vector3.up);
            string side = Mathf.Abs(angle) > 145 ? "Сзади" : Mathf.Abs(angle) < 20 ? "Прямо" : angle > 0 ? "Справа" : "Слева";
            return $"Пит-стоп №{selectedStop + 1} · {delta.magnitude:F0} м · {side}";
        }

        void LateUpdate()
        {
            var race = _Activities != null ? Lobby : null;
            var me = race != null && race.Started && World.Local != null ? race.Find(World.LocalId) : null;
            if (me == null || me.Out || GameLoading.Active)
            {
                if (pitHud != null) { pitHud.Destroy(); pitHud = null; }
                return;
            }

            if (hudToken != race.Token || countdownDigit != race.Countdown)
            {
                hudToken = race.Token;
                countdownDigit = race.Countdown;
                countdownAt = Time.unscaledTime;
                if (countdownDigit == 0) hudStart = Time.time;
                nextRanking = 0;
            }

            pitHud ??= new UiPainter("Заезд на острове", 10);
            pitHud.Begin();
            if (!MenuOpen && !InGameMenu.IsOpen)
            {
                if (countdownDigit > 0)
                {
                    float remaining = countdownDigit - Mathf.Clamp(Time.unscaledTime - countdownAt, .001f, .999f);
                    RaceTimer.DrawCountdown(pitHud, remaining, Screen.width, Screen.height);
                }
                else
                {
                    var course = _Activities.Course;
                    float elapsed = me.Time > 0 ? me.Time : Time.time - hudStart;
                    if (elapsed < 1.2f) RaceTimer.DrawGo(pitHud, Screen.width, Screen.height, elapsed);
                    float top = RaceTimer.DrawRaceClock(pitHud, elapsed);
                    if (race.Laps > 1)
                    {
                        int lap = Mathf.Min(race.Laps, 1 + (me.Next - 1) / (course.Gates.Length - 1));
                        RaceTimer.DrawLapPlate(pitHud, $"КРУГ {lap}/{race.Laps}", ref top);
                    }
                    if (Time.unscaledTime >= nextRanking)
                    {
                        nextRanking = Time.unscaledTime + .25f;
                        UpdateStandings(race, course);
                    }
                    RaceTimer.DrawStandings(pitHud, standings, top);
                }
            }
            pitHud.End();
        }

        void UpdateStandings(PitRace race, PitCourses.Course course)
        {
            order.Clear();
            foreach (var d in race.Drivers)
            {
                if (d.Out) continue;
                int gate = (d.Next - 1) % (course.Gates.Length - 1) + 1;
                var avatar = World.Get(d.Id);
                float distance = avatar == null ? float.PositiveInfinity :
                    (OpenWorldActivities.Position(avatar) - course.Path[course.Gates[gate]]).sqrMagnitude;
                order.Add((d, distance));
            }
            order.Sort((a, b) =>
            {
                var x = a.driver;
                var y = b.driver;
                if ((x.Time > 0) != (y.Time > 0)) return x.Time > 0 ? -1 : 1;
                int cmp = x.Time > 0 ? x.Time.CompareTo(y.Time) : y.Next.CompareTo(x.Next);
                if (cmp == 0 && x.Time <= 0) cmp = a.distance.CompareTo(b.distance);
                return cmp != 0 ? cmp : x.Id.CompareTo(y.Id);
            });
            while (standings.Count < order.Count) standings.Add(new RaceTimer.Racer());
            if (standings.Count > order.Count) standings.RemoveRange(order.Count, standings.Count - order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                var d = order[i].driver;
                var row = standings[i];
                row.Id = d.Id;
                row.Name = Short(d.Name) ?? "Игрок";
                row.Time = d.Time > 0 ? d.Time : -1;
            }
        }

        string RaceInfo(PitRace l, PitDriver me, Vector3 pos)
        {
            var course = _Activities.Course;
            int count = course.Gates.Length - 1;
            int gate = (me.Next - 1) % count + 1;
            int lap = (me.Next - 1) / count + 1;
            _Map.Guide(l.Stop, course, gate);
            var target = course.Path[course.Gates[gate]];
            string mode = l.Laps > 1 ? "" : $"Спринт · {(course.Length - course.Distance[course.Gates[gate]] + Vector3.Distance(pos, target)) / 1000:F1} км · ";
            string best = me.Best > 0 ? $" · лучший {me.Best:F1} с" : "";
            var hint = guide.Show(course, gate, pos, World.Local.Driving, lap == l.Laps);
            return $"{mode}КП {gate}/{count}{best}\n{hint}";
        }
    }
}
