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

# --- Excel ---
_Day = None
def _when(v):
    """Excelの日付。文字にすると 2026/12/31 や 9:30 になる"""
    global _Day
    if _Day is None:
        import datetime
        class ExcelDate(datetime.datetime):
            def __str__(self):
                t = self.hour or self.minute or self.second
                if self.year < 1900: return "%d:%02d" % (self.hour, self.minute) + (":%02d" % self.second if self.second else "")
                d = "%04d/%02d/%02d" % (self.year, self.month, self.day)
                return d + (" %02d:%02d:%02d" % (self.hour, self.minute, self.second) if t else "")
        _Day = ExcelDate
    return _Day(v.Year, v.Month, v.Day, v.Hour, v.Minute, v.Second)
def _out(v):
    from System import DateTime
    return _when(v) if isinstance(v, DateTime) else v
def _in(v):
    if v is None or isinstance(v, (str, bool, int, float)): return v
    if hasattr(v, "year") and hasattr(v, "month"):
        from System import DateTime
        return DateTime(v.year, v.month, v.day, getattr(v, "hour", 0), getattr(v, "minute", 0), getattr(v, "second", 0))
    return str(v)
def _head(cells):
    names = []
    for c in cells:
        n = str(_out(c)).replace("\n", "").strip(); k = n; i = 2
        while n and k in names: k = "%s_%d" % (n, i); i += 1
        names.append(k)
    return names

class Row(dict):
    """表の1行。row["列名"] で値、row.number で行番号"""
    def __missing__(self, k): raise KeyError("「%s」という列がありません。今ある列: %s" % (k, "、".join(self._names)))

class Book(object):
    """openExcel( ) で開いたブック。シート名を省くと、先頭のシート"""
    def __init__(self, x): self._x = x; self._top = {}; self._seen = {}  # _top: 見出しの行番号、_seen: 読んだ列名
    def __enter__(self): return self
    def __exit__(self, *a): self.close()
    @property
    def path(self): return self._x.File
    @property
    def sheets(self): return list(self._x.Sheets())
    @property
    def app(self): self._seen.clear(); return self._x.App
    @property
    def raw(self): self._seen.clear(); return self._x.Raw

    def _cols(self, sheet, head=None):
        """見出しの行を読み、{列名: 列番号} を返す"""
        if head is None: head = self._top.get(sheet, 1)
        self._top[sheet] = head
        r1, c1, r2, c2 = self._x.Area(sheet)
        names = _head(self._x.Block(sheet, head, c1, head, c2).Rows[0])
        cols = dict((n, c1 + i) for i, n in enumerate(names) if n); self._seen[sheet] = (names, cols)
        return names, cols, (r1, c1, r2, c2)
    def rows(self, sheet="", head=1):
        """見出しの行（head）より下を、1行ずつ {列名: 値} にして返す。空の行は飛ばす"""
        sheet = str(sheet); names, cols, area = self._cols(sheet, int(head)); out = []; shown = [n for n in names if n]
        if not shown: raise ValueError("%s行目に見出しがありません。見出しが別の行にあるなら rows(\"シート名\", head=行番号) と書いてください" % head)
        at = int(head) + 1
        while at <= area[2]:
            end = min(at + 1999, area[2]); b = self._x.Block(sheet, at, area[1], end, area[3])
            for i, cells in enumerate(b.Rows):
                if b.HasDate: cells = [_out(c) for c in cells]
                r = Row(zip(names, cells)); r.pop("", None)
                if all(v == "" for v in r.values()): continue
                r.number = at + i; r.sheet = sheet; r._names = shown; out.append(r)
            at = end + 1
        return out
    def _place(self, a):
        """(場所) (シート, 場所) (行, 列名) (シート, 行, 列名) を読み分ける"""
        a = list(a); sheet = ""
        if len(a) == 3 or (len(a) == 2 and isinstance(a[0], str)): sheet = str(a.pop(0))
        if len(a) == 1 and isinstance(a[0], str): return sheet, a[0], None
        if len(a) != 2 or not isinstance(a[0], (Row, int)): raise TypeError("場所は \"B3\"、または 行と\"列名\" で書いてください")
        row, col = a
        if isinstance(row, Row):
            if sheet and row.sheet and sheet != row.sheet: raise ValueError("この行は「%s」のものです。「%s」には使えません" % (row.sheet, sheet))
            sheet = sheet or row.sheet; n = row.number
        else: n = row
        if isinstance(col, int): return sheet, n, col
        names, cols = self._seen.get(sheet) or self._cols(sheet)[:2]
        if col not in cols: names, cols, area = self._cols(sheet)
        if col not in cols: raise KeyError("「%s」という列がありません。今ある列: %s" % (col, "、".join(n for n in names if n)))
        return sheet, n, cols[col]
    def get(self, *where):
        """値を読む。B2:D4 のような範囲なら、行ごとの一覧で返す"""
        s, r, c = self._place(where)
        b = self._x.ReadAt(s, r) if c is None else self._x.Block(s, r, c, r, c)
        rows = [[_out(v) for v in x] for x in b.Rows]
        return rows[0][0] if len(rows) == 1 and len(rows[0]) == 1 else rows
    def text(self, *where):
        """画面に見えているとおりの文字を読む"""
        s, r, c = self._place(where); return self._x.TextAt(s, r) if c is None else self._x.TextOf(s, r, c)
    def set(self, *a):
        """set("B3", 値)  set("シート", "B3", 値)  set(row, "列名", 値)"""
        if len(a) < 2: raise TypeError("set(場所, 値) のように書いてください")
        v = a[-1]; s, r, c = self._place(a[:-1])
        if c is None: self._x.WriteAt(s, r, _in(v))
        else: self._x.Write(s, r, c, _in(v))
        if isinstance(a[0], Row): a[0][a[1]] = v
        elif len(a) == 4 and isinstance(a[1], Row): a[1][a[2]] = v
    def formula(self, *a):
        """formula("B5", "=SUM(B2:B4)")  formula("シート", "B5", "=…")"""
        s, r, c = self._place(a[:-1])
        if c is not None: raise TypeError("式を入れる場所は \"B5\" のように書いてください")
        self._x.FormulaAt(s, r, str(a[-1]))
    def add(self, *a):
        """いちばん下に1行足す。add(["日時", "結果"], [now(), "OK"])  add({"日時": now()})  先頭にシート名も書ける"""
        from System import Array, Int32, Object
        a = list(a); sheet = str(a.pop(0)) if a and isinstance(a[0], str) else ""
        if len(a) == 1: names = [str(k) for k in a[0].keys()]; vals = [a[0][k] for k in a[0].keys()]
        else:
            names = [str(k) for k in a[0]]; vals = list(a[1])
            if len(names) != len(vals): raise ValueError("列名が %d 個、値が %d 個です。数をそろえてください" % (len(names), len(vals)))
        have, cols, area = self._cols(sheet)
        if not cols:
            top = self._top[sheet]; self._x.WriteRow(sheet, top, Array[Int32](range(1, len(names) + 1)), Array[Object](names)); cols = dict((n, i + 1) for i, n in enumerate(names)); last = top
        else:
            extra = [n for n in names if n not in cols]
            if extra: raise ValueError("列「%s」がありません。今ある列: %s" % ("、".join(extra), "、".join(n for n in have if n)))
            last = area[2]; top = self._top[sheet]
            while last > top:
                first = max(top + 1, last - 499); rows = self._x.Block(sheet, first, area[1], last, area[3]).Rows; n = len(rows)
                while n > 0 and all(v == "" for v in rows[n - 1]): n -= 1
                last = first + n - 1
                if n > 0: break
        self._x.WriteRow(sheet, last + 1, Array[Int32]([cols[n] for n in names]), Array[Object]([_in(v) for v in vals])); return last + 1
    def save(self, path="", overwrite=False): self._x.Save(str(path), bool(overwrite))
    def close(self): self._x.Close()
    def runMacro(self, name, *args):
        from System import Array, Object
        self._seen.clear()
        return _out(self._x.RunMacro(str(name), Array[Object]([_in(v) for v in args])))
def openExcel(path, show=False, readOnly=False, password="", macro=False, create=False):
    """Excelのブックを開く。もう開いていれば、それを使う"""
    return Book(_h.OpenExcel(str(path), bool(show), bool(readOnly), str(password), bool(macro), bool(create)))
