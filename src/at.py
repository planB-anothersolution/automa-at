# オートマの命令。スクリプトの「from at import *」で読み込まれる。
# _h は C# 側の Host（画面・マウス・キーボードの本体）

class FindFailed(Exception):
    pass

FOREVER = 1e9
WHEEL_UP = 1
WHEEL_DOWN = -1

class Settings(object):
    MinSimilarity = 0.7      # .similar() を書かなかったときの既定値
    AutoWaitTimeout = 3.0    # 秒数を書かなかったときに待つ時間
    Order = "dom,ui,image"   # 探す順番。XPath/CSS → UI Automation → 画像

class Key(object):
    ENTER = "\n"; TAB = "\t"; ESC = "\x1b"; BACKSPACE = "\b"; DELETE = "\x7f"; SPACE = " "
    UP = "\ue000"; RIGHT = "\ue001"; DOWN = "\ue002"; LEFT = "\ue003"
    PAGE_UP = "\ue004"; PAGE_DOWN = "\ue005"; END = "\ue006"; HOME = "\ue007"; INSERT = "\ue008"
    F1 = "\ue011"; F2 = "\ue012"; F3 = "\ue013"; F4 = "\ue014"; F5 = "\ue015"; F6 = "\ue016"
    F7 = "\ue017"; F8 = "\ue018"; F9 = "\ue019"; F10 = "\ue01a"; F11 = "\ue01b"; F12 = "\ue01c"
    SHIFT = "\ue020"; CTRL = "\ue021"; ALT = "\ue022"; WIN = "\ue023"

class KeyModifier(object):
    SHIFT = 1; CTRL = 2; WIN = 4; META = 4; ALT = 8
    KEY_SHIFT = 1; KEY_CTRL = 2; KEY_WIN = 4; KEY_META = 4; KEY_ALT = 8

_MODS = Key.SHIFT + Key.CTRL + Key.ALT + Key.WIN

def _is_mods(m):
    if isinstance(m, int):
        return True
    return isinstance(m, str) and len(m) > 0 and all(c in _MODS for c in m)

def _mods(m):
    if not m:
        return ""
    if isinstance(m, int):
        return "".join(k for bit, k in ((1, Key.SHIFT), (2, Key.CTRL), (4, Key.WIN), (8, Key.ALT)) if m & bit)
    if not _is_mods(m):
        raise TypeError("修飾キーは Key.CTRL などで指定してください")
    return m

class Location(object):
    def __init__(self, x, y):
        self.x = int(x); self.y = int(y)
    def getX(self): return self.x
    def getY(self): return self.y
    def offset(self, dx, dy): return Location(self.x + dx, self.y + dy)
    def __repr__(self): return "Location(%d, %d)" % (self.x, self.y)

class Pattern(object):
    def __init__(self, image):
        if isinstance(image, Pattern): self.__dict__.update(image.__dict__); return
        self._img = image; self._sim = None; self._off = None; self._ui = None
    def _with(self, **k):
        p = Pattern(self); p.__dict__.update(k); return p
    def similar(self, value):
        if not 0 < value <= 1:
            raise ValueError("similar() は 0 より大きく 1 以下で指定してください")
        return self._with(_sim=value)
    def exact(self): return self.similar(0.99)
    def targetOffset(self, dx, dy=None):
        if dy is None: dx, dy = dx.x, dx.y
        return self._with(_off=(int(dx), int(dy)))
    def ui(self, name, kind="", dx=0, dy=0):
        """UI Automationで、この名前の部品を探す（手がかりファイルより優先）"""
        return self._with(_ui=(str(name), str(kind), int(dx), int(dy)))
    def getFilename(self): return self._img
    def getTargetOffset(self): return Location(*(self._off or (0, 0)))
    def __repr__(self):
        s = 'Pattern("%s")' % self._img
        if self._sim is not None: s += ".similar(%s)" % self._sim
        if self._off: s += ".targetOffset(%d, %d)" % self._off
        if self._ui: s += ".ui(%r, %r)" % self._ui[:2]
        return s

def _pat(p):
    if isinstance(p, Pattern): return p
    if isinstance(p, str): return Pattern(p)
    raise TypeError('画像は "start.png" か Pattern("start.png") で指定してください: %r' % (p,))

class Region(object):
    def __init__(self, x, y=None, w=None, h=None):
        if isinstance(x, Region): x, y, w, h = x.x, x.y, x.w, x.h
        self.x = int(x); self.y = int(y); self.w = int(w); self.h = int(h)
    def _r(self): return self.x, self.y, self.w, self.h
    def getX(self): return self.x
    def getY(self): return self.y
    def getW(self): return self.w
    def getH(self): return self.h
    def getCenter(self): return Location(self.x + self.w // 2, self.y + self.h // 2)
    def getTarget(self): return self.getCenter()
    def __repr__(self): return "%s(%d, %d, %d, %d)" % (self.__class__.__name__, self.x, self.y, self.w, self.h)

    # --- 範囲をずらす ---
    def offset(self, dx, dy): return Region(self.x + dx, self.y + dy, self.w, self.h)
    def grow(self, n=50): return Region(self.x - n, self.y - n, self.w + n * 2, self.h + n * 2)
    nearby = grow
    def right(self, n): return Region(self.x + self.w, self.y, n, self.h)
    def left(self, n): return Region(self.x - n, self.y, n, self.h)
    def above(self, n): return Region(self.x, self.y - n, self.w, n)
    def below(self, n): return Region(self.x, self.y + self.h, self.w, n)

    # --- 探す ---
    def _search(self, p, timeout):
        p = _pat(p)
        sim = Settings.MinSimilarity if p._sim is None else p._sim
        x, y, w, h = self._r()
        hits = _h.Search(p._img, sim, x, y, w, h, float(timeout))
        return [Match(m, p) for m in hits]
    def _clued(self, p): return p._ui is not None or _h.HasClue(p._img)
    def _locate(self, p, timeout, order):
        u = p._ui or ("", "", 0, 0); o = p._off or (0, 0)
        whole = isinstance(self, _All)
        h = _h.Locate(p._img, -1.0 if p._sim is None else float(p._sim), p._off is not None, o[0], o[1], u[0], u[1], self.x, self.y, self.w, self.h, whole, float(timeout), order)
        if h is None: return None
        if p._ui and h.By == "ui": h.Dx += u[2]; h.Dy += u[3]
        return Match(h, p, True)
    def _fail(self, p, timeout):
        p = _pat(p)
        if self._clued(p): raise FindFailed("%s が %g 秒以内に1つに決まりませんでした。%s" % (p._img, timeout, _h.Why))
        need = Settings.MinSimilarity if p._sim is None else p._sim
        near = _h.Nearest(p._img, *self._r())
        raise FindFailed("%s が %g 秒以内に見つかりません（一番近い候補 %.2f / 必要 %.2f）" % (p._img, timeout, near, need))
    def exists(self, p, timeout=None):
        if timeout is None: timeout = Settings.AutoWaitTimeout
        p = _pat(p)
        if self._clued(p): return self._locate(p, timeout, Settings.Order)
        ms = self._search(p, timeout)
        if not ms: return None
        if len(ms) > 1:
            _h.Log("[注意] %s の候補が %d か所あります。一番近いもの（%.3f）を使います。" % (p._img, len(ms), ms[0].score))
        return ms[0]
    def wait(self, p, timeout=None):
        if isinstance(p, (int, float)):
            _h.Sleep(float(p)); return None
        if timeout is None: timeout = Settings.AutoWaitTimeout
        m = self.exists(p, timeout)
        if m is None: self._fail(p, timeout)
        return m
    def find(self, p): return self.wait(p)
    def findAll(self, p):
        ms = self._search(p, Settings.AutoWaitTimeout)
        if not ms: self._fail(p, Settings.AutoWaitTimeout)
        return iter(ms)
    def findAllList(self, p): return self._search(p, 0)
    def waitVanish(self, p, timeout=None):
        if timeout is None: timeout = Settings.AutoWaitTimeout
        import time
        end = time.time() + timeout
        p = _pat(p)
        while (self._locate(p, 0, Settings.Order) if self._clued(p) else self._search(p, 0)):
            if time.time() >= end: return False
            _h.Sleep(0.1)
        return True

    # --- 操作 ---
    def _dom(self, t):
        """専用Chromeの要素に決まったら、その Match を返す。違えば、決まった相手か元の t を返す"""
        if isinstance(t, (str, Pattern)): t = self.wait(t)
        return t, (t._hit if isinstance(t, Match) and t.by == "dom" else None)
    def _point(self, t, order=None):
        if t is None:
            raise FindFailed("操作する相手がありません（None）。exists() の結果を確かめてください。")
        if isinstance(t, (str, Pattern)):
            p = _pat(t)
            if order and self._clued(p):
                t = self._locate(p, Settings.AutoWaitTimeout, order)
                if t is None: self._fail(p, Settings.AutoWaitTimeout)
            else: t = self.wait(p)
        if isinstance(t, Match) and t.by == "dom": raise TypeError("この操作は、画面の位置が必要です。wait() の結果ではなく、画像の名前を直接書いてください。")
        if isinstance(t, Region): t = t.getTarget()
        if not isinstance(t, Location): raise TypeError("ここには画像・Match・Region・Location を指定してください: %r" % (t,))
        return t
    def _click(self, args, button, count):
        t = args[0] if args else self
        mods = _mods(args[1]) if len(args) > 1 else ""
        t, d = self._dom(t)
        if d is not None:
            _h.DomClick(d, button, count, mods); return 1
        p = self._point(t)
        _h.Click(p.x, p.y, button, count, mods)
        return 1
    def click(self, *a): return self._click(a, "left", 1)
    def doubleClick(self, *a): return self._click(a, "left", 2)
    def rightClick(self, *a): return self._click(a, "right", 1)
    def hover(self, *a):
        t, d = self._dom(a[0] if a else self)
        if d is not None: _h.DomClick(d, "", 0, "")
        else: p = self._point(t); _h.Move(p.x, p.y)
        return 1
    mouseMove = hover
    def dragDrop(self, a, b):
        a = self._point(a, "ui,image"); b = self._point(b, "ui,image"); _h.Drag(a.x, a.y, b.x, b.y); return 1
    def wheel(self, *a):
        """wheel(方向, 回数) または wheel(相手, 方向, 回数)"""
        a = list(a)
        if len(a) == 3: self.hover(a.pop(0))
        _h.Wheel(int(a[0]) * int(a[1])); return 1
    def type(self, *a):
        a = list(a); mods = ""
        if len(a) == 3 or (len(a) == 2 and _is_mods(a[1])): mods = _mods(a.pop())
        if len(a) == 2: self.click(a.pop(0))
        _h.Type(str(a[0]), mods); return 1
    def select(self, p, text):
        """選択欄（プルダウン）から、書いた文字の選択肢を選ぶ"""
        t, d = self._dom(p)
        if d is None: raise TypeError("select() は、専用Chromeで記録した選択欄にだけ使えます")
        _h.DomSelect(d, str(text)); return 1
    def paste(self, *a):
        if len(a) == 2: self.click(a[0])
        _h.Paste(str(a[-1])); return 1
    def highlight(self, sec=1):
        if isinstance(self, Match) and self.by == "dom": _h.DomMark(self._hit, float(sec))
        else: _h.Highlight(self.x, self.y, self.w, self.h, float(sec))
        return self
    def text(self): return getText(self)

class Match(Region):
    def __init__(self, hit, pattern, clued=False):
        Region.__init__(self, hit.X, hit.Y, hit.W, hit.H)
        self.score = hit.Score; self._p = pattern; self._hit = hit; self._clued_hit = clued; self.by = hit.By
    def getScore(self): return self.score
    def getTarget(self):
        if self._p._off and not self._clued_hit: return self.getCenter().offset(*self._p._off)
        return self.getCenter().offset(self._hit.Dx, self._hit.Dy)
    def __repr__(self): return "Match(%d, %d, %d, %d) score=%.3f" % (self.x, self.y, self.w, self.h, self.score)

class _All(Region): pass  # 範囲を決めない検索（全モニターと専用Chrome）

class Screen(Region):
    def __init__(self, n=0):
        if not 0 <= n < _h.ScreenCount: raise ValueError("モニター %d はありません（0～%d）" % (n, _h.ScreenCount - 1))
        Region.__init__(self, *_h.ScreenRect(n))
    @staticmethod
    def getNumberScreens(): return _h.ScreenCount

class OCR(object):
    @staticmethod
    def readText(r):
        raise NotImplementedError("OCRはまだ未対応です（今後の版で追加予定）")

# --- Region を付けずに書いたときは、全モニターが対象 ---
def _all(): return _All(*_h.ScreenRect(-1))
def find(p): return _all().find(p)
def findAll(p): return _all().findAll(p)
def wait(p, timeout=None): return _all().wait(p, timeout)
def exists(p, timeout=None): return _all().exists(p, timeout)
def waitVanish(p, timeout=None): return _all().waitVanish(p, timeout)
def click(t, *a): return _all().click(t, *a)
def doubleClick(t, *a): return _all().doubleClick(t, *a)
def rightClick(t, *a): return _all().rightClick(t, *a)
def hover(t): return _all().hover(t)
def mouseMove(t): return _all().hover(t)
def dragDrop(a, b): return _all().dragDrop(a, b)
def wheel(*a): return _all().wheel(*a)
def setAutoWaitTimeout(sec): Settings.AutoWaitTimeout = float(sec)
def getAutoWaitTimeout(): return Settings.AutoWaitTimeout
def paste(*a): return _all().paste(*a)
def keyDown(k): _h.KeyDown(k)
def keyUp(k): _h.KeyUp(k)
def exit(code=0): raise SystemExit(code)

# --- 知らせる・止める ---
class Failed(Exception): pass
def log(*a): print(*a)
def stop(reason=""):
    """理由をログに書いて中断する（終了コード3）"""
    _h.Log("[中断] " + str(reason)); raise SystemExit(3)
def fail(reason=""): raise Failed(str(reason))
def confirm(msg, title="確認"): return _h.Confirm(str(msg), title)
def ask(msg, default="", secret=False):
    """文字を入れてもらう。キャンセルされたら、そこで中断する"""
    r = _h.AskText(str(msg), str(default), bool(secret))
    if r is None: stop("入力がキャンセルされました")
    return r
def choose(msg, items):
    """1つ選んでもらう。キャンセルされたら、そこで中断する"""
    from System import Array, String
    items = list(items); n = _h.Choose(str(msg), Array[String]([str(i) for i in items]))
    if n < 0: stop("選択がキャンセルされました")
    return items[n]
def runAt(name):
    """となりの別の .at を動かす"""
    n = _h.RunAt(str(name))
    if n == 3: raise SystemExit(3)
    if n: fail("%s が失敗しました" % name)

# --- 文字とデータ ---
def getText(t):
    """目印の場所の文字を取り出す"""
    m = _all().wait(t) if isinstance(t, (str, Pattern)) else t
    if isinstance(m, Match) and m.by == "dom": return _h.DomText(m._hit)
    p = _all()._point(m); return _h.PartText(p.x, p.y)
def runJs(code):
    import json
    return json.loads(_h.Js(str(code)))
def pageText(): return runJs("document.body ? document.body.innerText : ''")
def pageUrl(): return runJs("location.href")
def readText(file): return _h.ReadText(str(file))
def writeText(file, text, append=False): _h.WriteText(str(file), str(text) + ("\n" if append else ""), bool(append), False)
def writeJson(file, data):
    import json
    _h.WriteText(str(file), json.dumps(data, ensure_ascii=False, indent=2), False, False)
def readJson(file):
    import json
    return json.loads(_h.ReadText(str(file)))
def _cells(text):
    """CSVを、行の一覧にする（"" で囲んだ中の改行やカンマにも対応）"""
    rows = []; row = []; cell = []; q = False; i = 0; n = len(text); used = False
    while i < n:
        c = text[i]
        if q:
            if c == '"':
                if i + 1 < n and text[i + 1] == '"': cell.append('"'); i += 1
                else: q = False
            else: cell.append(c)
        elif c == '"': q = True; used = True
        elif c == ",": row.append("".join(cell)); cell = []; used = True
        elif c == "\n":
            if used or cell: row.append("".join(cell)); rows.append(row)
            row = []; cell = []; used = False
        else: cell.append(c)
        i += 1
    if used or cell: row.append("".join(cell)); rows.append(row)
    return rows
def readCsv(file):
    """1行目を列名として読み、{列名: 値} の一覧で返す"""
    rows = _cells(_h.ReadText(str(file)))
    if not rows: return []
    head = [h.strip() for h in rows[0]]
    return [dict(zip(head, r + [""] * (len(head) - len(r)))) for r in rows[1:]]
def _line(cells):
    out = []
    for c in cells:
        s = "" if c is None else str(c)
        if any(x in s for x in ',"\n\r'): s = '"' + s.replace('"', '""') + '"'
        out.append(s)
    return ",".join(out) + "\n"
def appendCsv(file, columns, values=None):
    """1行足す。なければ列名つきで作る。あれば、そのファイルの列の順に合わせる
    appendCsv("結果.csv", ["日時", "結果"], [now(), "OK"]) または appendCsv("結果.csv", {"日時": now(), "結果": "OK"})"""
    file = str(file); head = None
    if values is None: row = dict(columns); names = list(row.keys())
    else:
        names = [str(c) for c in columns]; values = list(values)
        if len(names) != len(values): raise ValueError("列名が %d 個、値が %d 個です。数をそろえてください" % (len(names), len(values)))
        row = dict(zip(names, values))
    if _h.FileExists(file):
        old = _cells(_h.ReadText(file)); head = old[0] if old else None
    if head is None: _h.WriteText(file, _line(names) + _line([row[k] for k in names]), False, True); return
    extra = [k for k in names if k not in head]
    if extra: raise ValueError("%s に列「%s」がありません。今ある列: %s" % (file, "、".join(extra), "、".join(head)))
    _h.WriteText(file, _line([row.get(k, "") for k in head]), True, True)
def getClipboard(): return _h.GetClip()
def setClipboard(text): _h.SetClip(str(text))
def now(form="%Y/%m/%d %H:%M:%S"):
    import datetime
    return datetime.datetime.now().strftime(form)
def screenshot(file, region=None):
    r = (region.x, region.y, region.w, region.h) if region is not None else (0, 0, 0, 0)
    return _h.Screenshot(str(file), *r)

# --- アプリと窓 ---
def openApp(path, args=""): _h.OpenApp(str(path), str(args))
def focusWindow(title, timeout=10): _h.FocusWindow(str(title), float(timeout))
def windowExists(title, timeout=0): return _h.WindowExists(str(title), float(timeout))
def closeWindow(title): _h.CloseWindow(str(title))
def select(p, text): return _all().select(p, text)
def openChrome(url): _h.OpenChrome(str(url))
def sleep(sec): _h.Sleep(float(sec))
def popup(msg, title="オートマ"): _h.Popup(str(msg), title)
def type(*a): return _all().type(*a)
