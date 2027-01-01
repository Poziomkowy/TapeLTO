// Tasma.exe - dopisywanie i odtwarzanie plikow na tasmie (tar.exe z Windows)
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

static class Naped {
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
  static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int done, IntPtr ov);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int done, IntPtr ov);
  [DllImport("kernel32.dll")] static extern uint SetTapePosition(SafeFileHandle h, uint method, uint part, uint low, uint high, bool immediate);
  [DllImport("kernel32.dll")] static extern uint GetTapePosition(SafeFileHandle h, uint type, out uint part, out uint low, out uint high);
  [DllImport("kernel32.dll")] static extern uint SetTapeParameters(SafeFileHandle h, uint operation, ref uint blockSize);
  [DllImport("kernel32.dll")] static extern uint GetTapeParameters(SafeFileHandle h, uint operation, ref uint size, out Nosnik info);
  [DllImport("kernel32.dll")] static extern uint WriteTapemark(SafeFileHandle h, uint type, uint count, bool immediate);
  [DllImport("kernel32.dll")] static extern uint EraseTape(SafeFileHandle h, uint type, bool immediate);
  [DllImport("kernel32.dll")] static extern uint PrepareTape(SafeFileHandle h, uint operation, bool immediate);

  [StructLayout(LayoutKind.Sequential)]
  public struct Nosnik { public long Pojemnosc; public long Wolne; public uint Blok; public uint Partycje; public int Zabezpieczona; }

  public const int Blok = 65536;
  const int ZNACZNIK = 1101, BRAK_DANYCH = 1104;

  public static string Opis(int kod) { return new Win32Exception(kod).Message + " (kod " + kod + ")"; }

  public static SafeFileHandle Otworz(bool zapis) {
    uint access = zapis ? 0xC0000000u : 0x80000000u;
    SafeFileHandle h = CreateFile(@"\\.\Tape0", access, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
    if (h.IsInvalid) throw new Exception("Nie można otworzyć napędu: " + Opis(Marshal.GetLastWin32Error()));
    try { Przewin(h); } catch { h.Close(); throw; }
    uint zmienny = 0;
    SetTapeParameters(h, 0, ref zmienny);
    return h;
  }

  public static void Przewin(SafeFileHandle h) {
    uint r = 0;
    for (int i = 0; i < 10; i++) {
      r = SetTapePosition(h, 0, 0, 0, 0, false);
      if (r == 0) return;
      Thread.Sleep(3000);
    }
    throw new Exception("Nie można przewinąć taśmy: " + Opis((int)r));
  }

  public static Nosnik Info(SafeFileHandle h) {
    Nosnik n;
    uint rozmiar = (uint)Marshal.SizeOf(typeof(Nosnik));
    uint r = GetTapeParameters(h, 0, ref rozmiar, out n);
    if (r != 0) throw new Exception("Nie można odczytać danych kasety: " + Opis((int)r));
    return n;
  }

  public static void Znacznik(SafeFileHandle h) {
    uint r = WriteTapemark(h, 1, 1, false);
    if (r != 0) throw new Exception("Błąd znacznika końca: " + Opis((int)r));
  }

  // Ustawia tasme za ostatnim zapisem, pilnujac, zeby poprzedni byl zamkniety znacznikiem
  public static void NaKoniec(SafeFileHandle h) {
    uint r = SetTapePosition(h, 4, 0, 0, 0, false);
    if (r != 0) throw new Exception("Nie można znaleźć końca danych: " + Opis((int)r) + ". Nic nie zapisano.");
    r = SetTapePosition(h, 5, 0, 0xFFFFFFFFu, 0xFFFFFFFFu, false);
    if (r == 1102) return; // pusta tasma
    if (r != 0 && r != ZNACZNIK) throw new Exception("Nie można sprawdzić końca danych: " + Opis((int)r) + ". Nic nie zapisano.");
    uint e = SetTapePosition(h, 4, 0, 0, 0, false);
    if (e != 0) throw new Exception("Nie można wrócić na koniec danych: " + Opis((int)e));
    if (r == 0) Znacznik(h);
  }

  public static ulong Pozycja(SafeFileHandle h) {
    uint part, low, high;
    uint r = GetTapePosition(h, 1, out part, out low, out high);
    if (r != 0) throw new Exception("Nie można odczytać pozycji: " + Opis((int)r));
    return ((ulong)high << 32) | low;
  }

  public static void IdzDo(SafeFileHandle h, ulong blok) {
    uint r = SetTapePosition(h, 2, 0, (uint)blok, (uint)(blok >> 32), false);
    if (r != 0) throw new Exception("Nie można ustawić pozycji: " + Opis((int)r));
  }

  // Poczatki wszystkich zapisow (numery blokow)
  public static List<ulong> Zapisy(SafeFileHandle h) {
    Przewin(h);
    List<ulong> lista = new List<ulong>();
    byte[] buf = new byte[Blok];
    while (true) {
      ulong poz = Pozycja(h);
      int ile;
      if (!ReadFile(h, buf, buf.Length, out ile, IntPtr.Zero)) {
        int e = Marshal.GetLastWin32Error();
        if (e == ZNACZNIK) continue;
        if (e == BRAK_DANYCH) break;
        throw new Exception("Błąd odczytu: " + Opis(e));
      }
      if (ile == 0) break;
      lista.Add(poz);
      uint r = SetTapePosition(h, 6, 0, 1, 0, false);
      if (r == BRAK_DANYCH) break;
      if (r != 0) throw new Exception("Błąd przewijania: " + Opis((int)r));
    }
    return lista;
  }

  public static void Zapisz(SafeFileHandle h, byte[] buf) {
    int ile;
    if (!WriteFile(h, buf, Blok, out ile, IntPtr.Zero) || ile != Blok) {
      int e = Marshal.GetLastWin32Error();
      throw new Exception("Błąd zapisu (taśma pełna lub zabezpieczona?): " + Opis(e));
    }
  }

  // Zwraca 0 na koncu zapisu
  public static int Czytaj(SafeFileHandle h, byte[] buf) {
    int ile;
    if (!ReadFile(h, buf, buf.Length, out ile, IntPtr.Zero)) {
      int e = Marshal.GetLastWin32Error();
      if (e == ZNACZNIK) return 0;
      if (e == BRAK_DANYCH) throw new Exception("Ten zapis jest niekompletny (przerwany).");
      throw new Exception("Błąd odczytu: " + Opis(e));
    }
    return ile;
  }

  // Ustawia koniec danych w biezacym miejscu; wszystko dalej przepada
  public static void Utnij(SafeFileHandle h) {
    uint r = EraseTape(h, 0, false);
    if (r != 0) throw new Exception("Nie można skasować: " + Opis((int)r));
  }

  public static void Wysun(SafeFileHandle h) {
    uint r = PrepareTape(h, 1, false);
    if (r != 0) throw new Exception("Nie można wysunąć kasety: " + Opis((int)r));
  }
}

// TreeView bez bledu z dwuklikiem w pole wyboru
class Drzewo : TreeView {
  protected override void WndProc(ref Message m) {
    if (m.Msg == 0x203) m.Msg = 0x201;
    base.WndProc(ref m);
  }
}

class Okno : Form {
  // pusty plik w kazdym zapisie; w jego nazwie jest data sporzadzenia
  const string ZNAK = ".tasma-data_";
  const string FORMAT = "yyyyMMdd_HHmmss";
  [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

  readonly TextBox log = new TextBox();
  readonly FlowLayoutPanel pasek = new FlowLayoutPanel();
  readonly Drzewo drzewo = new Drzewo();
  readonly CheckBox sprawdzaj = new CheckBox();
  readonly Label stan = new Label();
  readonly Queue<string> kolejka = new Queue<string>();
  volatile bool zajety;
  string nazwaZapisu = "";
  readonly Dictionary<int, List<string>> spisy = new Dictionary<int, List<string>>();

  Okno() {
    Text = "Taśma LTO - wersja 2";
    ClientSize = new Size(860, 620);
    StartPosition = FormStartPosition.CenterScreen;
    Font = new Font("Segoe UI", 10);

    pasek.Dock = DockStyle.Top;
    pasek.AutoSize = true;
    pasek.Padding = new Padding(6);
    Przycisk("Dodaj folder", delegate { DodajFolder(); });
    Przycisk("Dodaj pliki", delegate { DodajPliki(); });
    Przycisk("Pokaż zawartość", delegate { Start(Zawartosc); });
    Przycisk("Odtwórz zaznaczone", delegate { Odtworz(); });
    Przycisk("Skasuj zaznaczone", delegate { Skasuj(); });
    Przycisk("Wysuń kasetę", delegate { Start(Wysun); });
    Przycisk("Wyczyść i zapisz od nowa", delegate { OdNowa(); });
    sprawdzaj.Text = "Sprawdź po zapisie";
    sprawdzaj.Checked = true;
    sprawdzaj.AutoSize = true;
    sprawdzaj.Margin = new Padding(8, 9, 3, 3);
    pasek.Controls.Add(sprawdzaj);

    log.Multiline = true;
    log.ReadOnly = true;
    log.ScrollBars = ScrollBars.Both;
    log.WordWrap = false;
    log.MaxLength = int.MaxValue;
    log.Dock = DockStyle.Bottom;
    log.Height = 160;
    drzewo.CheckBoxes = true;
    drzewo.Dock = DockStyle.Fill;
    drzewo.AfterCheck += delegate(object s, TreeViewEventArgs e) {
      if (e.Action != TreeViewAction.Unknown) Zaznacz(e.Node, e.Node.Checked);
    };
    stan.Dock = DockStyle.Bottom;
    stan.Height = 26;
    stan.Text = "Gotowy.";

    Controls.Add(drzewo);
    Controls.Add(log);
    Controls.Add(stan);
    Controls.Add(pasek);

    System.Windows.Forms.Timer zegar = new System.Windows.Forms.Timer();
    zegar.Interval = 250;
    zegar.Tick += delegate { Wypisz(); };
    zegar.Start();

    FormClosing += delegate(object s, FormClosingEventArgs e) {
      if (zajety) { e.Cancel = true; MessageBox.Show("Poczekaj na koniec operacji na taśmie."); }
    };
  }

  void Przycisk(string tekst, EventHandler akcja) {
    Button b = new Button();
    b.Text = tekst;
    b.AutoSize = true;
    b.Height = 34;
    b.Click += akcja;
    pasek.Controls.Add(b);
  }

  void Pisz(string t) { if (t != null) lock (kolejka) kolejka.Enqueue(t); }

  void Wypisz() {
    StringBuilder sb = new StringBuilder();
    lock (kolejka) while (kolejka.Count > 0) sb.AppendLine(kolejka.Dequeue());
    if (sb.Length > 0) log.AppendText(sb.ToString());
  }

  void Start(Action praca) {
    if (zajety) return;
    zajety = true;
    pasek.Enabled = false;
    stan.Text = "Pracuję... nie wyłączaj napędu ani komputera.";
    Thread t = new Thread(delegate() {
      SetThreadExecutionState(0x80000001u); // nie usypiaj
      string wynik = "Gotowe.";
      try { praca(); }
      catch (Exception e) { wynik = "BŁĄD - szczegóły powyżej."; Pisz("BŁĄD: " + e.Message); }
      SetThreadExecutionState(0x80000000u);
      BeginInvoke((Action)delegate {
        zajety = false;
        pasek.Enabled = true;
        stan.Text = wynik;
        Pisz(wynik);
        Wypisz();
      });
    });
    t.IsBackground = true;
    t.Start();
  }

  static string Cytuj(string s) { if (s.EndsWith("\\")) s += "\\"; return "\"" + s + "\""; }

  Process Tar(string args, bool wejscie, bool wyjscie) {
    ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe"), args);
    p.UseShellExecute = false;
    p.CreateNoWindow = true;
    p.RedirectStandardInput = wejscie;
    p.RedirectStandardOutput = wyjscie;
    p.RedirectStandardError = true;
    p.StandardErrorEncoding = Encoding.Default;
    if (wyjscie && wejscie) p.StandardOutputEncoding = Encoding.Default;
    Process tar = new Process();
    tar.StartInfo = p;
    tar.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { Pisz(e.Data); };
    tar.Start();
    tar.BeginErrorReadLine();
    return tar;
  }

  static string Hex(byte[] b) { return BitConverter.ToString(b); }

  string WybierzFolder(string opis) {
    using (FolderBrowserDialog d = new FolderBrowserDialog()) {
      d.Description = opis;
      return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    }
  }

  string ArgumentyFolderu(string folder) {
    DirectoryInfo d = new DirectoryInfo(folder);
    if (d.Parent == null) { MessageBox.Show("Wybierz folder, a nie cały dysk."); return null; }
    return "-c -v -f - -C " + Cytuj(d.Parent.FullName) + " " + Cytuj("./" + d.Name);
  }

  bool PytajONazwe() {
    using (Form f = new Form())
    using (TextBox pole = new TextBox())
    using (Label opis = new Label())
    using (Button ok = new Button())
    using (Button anuluj = new Button()) {
      f.Text = "Nazwa zapisu";
      f.Font = Font;
      f.ClientSize = new Size(400, 120);
      f.FormBorderStyle = FormBorderStyle.FixedDialog;
      f.StartPosition = FormStartPosition.CenterParent;
      f.MinimizeBox = false;
      f.MaximizeBox = false;
      opis.Text = "Nazwa (może zostać pusta, datę program doda sam):";
      opis.SetBounds(12, 10, 376, 24);
      pole.SetBounds(12, 40, 376, 26);
      pole.MaxLength = 40;
      ok.Text = "Zapisz";
      ok.DialogResult = DialogResult.OK;
      ok.SetBounds(202, 78, 90, 30);
      anuluj.Text = "Anuluj";
      anuluj.DialogResult = DialogResult.Cancel;
      anuluj.SetBounds(298, 78, 90, 30);
      f.Controls.AddRange(new Control[] { opis, pole, ok, anuluj });
      f.AcceptButton = ok;
      f.CancelButton = anuluj;
      if (f.ShowDialog(this) != DialogResult.OK) return false;
      nazwaZapisu = pole.Text.Trim();
      return true;
    }
  }

  void DodajFolder() {
    string f = WybierzFolder("Folder do dopisania na taśmie");
    if (f == null) return;
    string args = ArgumentyFolderu(f);
    if (args == null) return;
    bool spr = sprawdzaj.Checked;
    if (!PytajONazwe()) return;
    drzewo.Nodes.Clear();
    Start(delegate { Zapisz(args, false, spr); });
  }

  void DodajPliki() {
    using (OpenFileDialog d = new OpenFileDialog()) {
      d.Multiselect = true;
      d.Title = "Pliki do dopisania na taśmie (z jednego folderu)";
      if (d.ShowDialog(this) != DialogResult.OK) return;
      StringBuilder a = new StringBuilder("-c -v -f - -C " + Cytuj(Path.GetDirectoryName(d.FileNames[0])));
      foreach (string plik in d.FileNames) a.Append(" ").Append(Cytuj("./" + Path.GetFileName(plik)));
      if (a.Length > 30000) { MessageBox.Show("Za dużo plików naraz. Użyj przycisku Dodaj folder."); return; }
      string args = a.ToString();
      bool spr = sprawdzaj.Checked;
      if (!PytajONazwe()) return;
      drzewo.Nodes.Clear();
      Start(delegate { Zapisz(args, false, spr); });
    }
  }

  void OdNowa() {
    if (MessageBox.Show("WSZYSTKO, co jest na kasecie, zostanie utracone. Kontynuować?", "Uwaga",
        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
    string f = WybierzFolder("Folder do zapisania od początku taśmy");
    if (f == null) return;
    string args = ArgumentyFolderu(f);
    if (args == null) return;
    bool spr = sprawdzaj.Checked;
    if (!PytajONazwe()) return;
    drzewo.Nodes.Clear();
    Start(delegate { Zapisz(args, true, spr); });
  }

  void Zapisz(string args, bool odNowa, bool sprawdz) {
    using (SafeFileHandle h = Naped.Otworz(true))
    using (SHA256 sha = SHA256.Create()) {
      if (Naped.Info(h).Zabezpieczona != 0) throw new Exception("Kaseta jest zabezpieczona przed zapisem.");
      if (!odNowa) { Pisz("Szukam końca danych na taśmie..."); Naped.NaKoniec(h); }
      ulong poczatek = Naped.Pozycja(h);
      byte[] buf = new byte[Naped.Blok];
      long razem = 0, prog = 1L << 30;
      bool ostrzezenie;
      string tmp = Path.Combine(Path.GetTempPath(), "t" + Guid.NewGuid().ToString("N").Substring(0, 8));
      Directory.CreateDirectory(tmp);
      string znak = ZNAK + DateTime.Now.ToString(FORMAT, System.Globalization.CultureInfo.InvariantCulture);
      if (nazwaZapisu.Length > 0)
        znak += "_" + Convert.ToBase64String(Encoding.UTF8.GetBytes(nazwaZapisu)).Replace('+', '-').Replace('/', '~').TrimEnd('=');
      File.WriteAllText(Path.Combine(tmp, znak), "");
      const string start = "-c -v -f - ";
      Process tar = Tar(start + "-C " + Cytuj(tmp) + " " + Cytuj("./" + znak) + " " + args.Substring(start.Length), false, true);
      try {
        Stream s = tar.StandardOutput.BaseStream;
        while (true) {
          int ile = 0, n;
          while (ile < buf.Length && (n = s.Read(buf, ile, buf.Length - ile)) > 0) ile += n;
          if (ile == 0) break;
          Array.Clear(buf, ile, buf.Length - ile);
          Naped.Zapisz(h, buf);
          sha.TransformBlock(buf, 0, buf.Length, null, 0);
          razem += buf.Length;
          if (razem >= prog) { Pisz("--- zapisano " + (razem >> 30) + " GB"); prog += 1L << 30; }
          if (ile < buf.Length) break;
        }
        tar.WaitForExit();
        ostrzezenie = tar.ExitCode != 0;
      } catch {
        if (razem > 0) { try { Naped.Znacznik(h); } catch (Exception) { } }
        throw;
      } finally {
        if (!tar.HasExited) tar.Kill();
        try { Directory.Delete(tmp, true); } catch (Exception) { }
      }
      if (razem == 0) throw new Exception("tar nie przekazał żadnych danych.");
      Naped.Znacznik(h);
      sha.TransformFinalBlock(buf, 0, 0);
      Pisz("Zapisano " + (razem >> 20) + " MB (bajtów: " + razem + ").");
      if (sprawdz) {
        Pisz("Sprawdzam zapis...");
        Naped.IdzDo(h, poczatek);
        using (SHA256 sha2 = SHA256.Create()) {
          int ile;
          while ((ile = Naped.Czytaj(h, buf)) > 0) sha2.TransformBlock(buf, 0, ile, null, 0);
          sha2.TransformFinalBlock(buf, 0, 0);
          if (Hex(sha.Hash) != Hex(sha2.Hash)) throw new Exception("Dane na taśmie NIE zgadzają się z zapisem!");
          Pisz("Weryfikacja OK.");
        }
      }
      Pisz("Wolne na kasecie: ok. " + (Naped.Info(h).Wolne / 1000000000L) + " GB");
      if (ostrzezenie) throw new Exception("tar zgłosił błąd - część plików mogła zostać pominięta.");
    }
  }

  // Przekazuje jeden zapis z tasmy do tar.exe; lista != null zbiera nazwy
  void Przekaz(SafeFileHandle h, string args, List<string> lista) {
    byte[] buf = new byte[Naped.Blok];
    Process tar = Tar(args, true, lista != null);
    try {
      if (lista != null) {
        tar.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lista.Add(e.Data); };
        tar.BeginOutputReadLine();
      }
      int ile;
      long bajty = 0;
      bool przerwane = false;
      while ((ile = Naped.Czytaj(h, buf)) > 0) {
        bajty += ile;
        try { tar.StandardInput.BaseStream.Write(buf, 0, ile); }
        catch (IOException) { przerwane = true; break; }
      }
      Pisz("Przeczytano z taśmy bajtów: " + bajty + (przerwane ? " (tar zakończył wcześniej)" : " (do znacznika końca)"));
      try { tar.StandardInput.Close(); } catch (IOException) { }
      tar.WaitForExit();
      if (tar.ExitCode != 0) throw new Exception("tar zgłosił błąd przy odczycie.");
    } finally { if (!tar.HasExited) tar.Kill(); }
  }

  void Zawartosc() {
    BeginInvoke((Action)delegate { drzewo.Nodes.Clear(); });
    using (SafeFileHandle h = Naped.Otworz(false)) {
      Pisz("Szukam zapisów...");
      List<ulong> zapisy = Naped.Zapisy(h);
      for (int i = 0; i < zapisy.Count; i++) {
        int nr = i + 1;
        Pisz("Czytam zapis nr " + nr + " z " + zapisy.Count + "...");
        List<string> nazwy = new List<string>();
        try {
          Naped.IdzDo(h, zapisy[i]);
          Przekaz(h, "-t -f -", nazwy);
        } catch (Exception e) { Pisz("Zapis nr " + nr + " niepełny lub uszkodzony: " + e.Message); }
        BeginInvoke((Action)delegate { DodajDoDrzewa(nr, nazwy); });
      }
      Pisz("Liczba zapisów: " + zapisy.Count);
      Pisz("Wolne na kasecie: ok. " + (Naped.Info(h).Wolne / 1000000000L) + " GB");
    }
  }

  void DodajDoDrzewa(int nr, List<string> nazwy) {
    spisy[nr] = nazwy;
    drzewo.BeginUpdate();
    TreeNode korzen = drzewo.Nodes.Add("Zapis nr " + nr + " (bez daty)");
    korzen.Name = nr.ToString();
    Dictionary<string, TreeNode> znane = new Dictionary<string, TreeNode>(StringComparer.Ordinal);
    foreach (string nazwa in nazwy) {
      string goly = nazwa.StartsWith("./") ? nazwa.Substring(2) : nazwa;
      if (goly.StartsWith(ZNAK)) {
        DateTime kiedy;
        string reszta = goly.Substring(ZNAK.Length);
        if (reszta.Length >= FORMAT.Length && DateTime.TryParseExact(reszta.Substring(0, FORMAT.Length), FORMAT,
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out kiedy)) {
          string data = kiedy.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
          string tytul = "";
          if (reszta.Length > FORMAT.Length + 1) {
            try {
              string b64 = reszta.Substring(FORMAT.Length + 1).Replace('-', '+').Replace('~', '/');
              b64 = b64.PadRight((b64.Length + 3) / 4 * 4, '=');
              tytul = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            } catch (FormatException) { }
          }
          korzen.Text = tytul.Length > 0 ? tytul + "  (" + data + ")" : data;
          continue;
        }
      }
      TreeNode rodzic = korzen;
      string sciezka = "";
      foreach (string czesc in nazwa.TrimEnd('/').Split('/')) {
        sciezka = sciezka.Length == 0 ? czesc : sciezka + "/" + czesc;
        if (czesc == ".") continue;
        TreeNode wezel;
        if (!znane.TryGetValue(sciezka, out wezel)) {
          wezel = rodzic.Nodes.Add(czesc);
          wezel.Tag = sciezka;
          znane[sciezka] = wezel;
        }
        rodzic = wezel;
      }
    }
    korzen.Expand();
    drzewo.EndUpdate();
  }

  static void Zaznacz(TreeNode w, bool stan) {
    foreach (TreeNode d in w.Nodes) { d.Checked = stan; Zaznacz(d, stan); }
  }

  static bool Caly(TreeNode w) {
    if (!w.Checked) return false;
    foreach (TreeNode d in w.Nodes) if (!Caly(d)) return false;
    return true;
  }

  // tar traktuje nazwy jak wzorce, wiec znaki specjalne trzeba poprzedzic ukosnikiem
  static string Wzorzec(string s) {
    StringBuilder b = new StringBuilder();
    foreach (char c in s) {
      if (c == '*' || c == '?' || c == '[' || c == ']' || c == '\\') b.Append('\\');
      b.Append(c);
    }
    return b.ToString();
  }

  static void Zbierz(TreeNode w, List<string> wybrane) {
    if (w.Tag != null && Caly(w)) { wybrane.Add(Wzorzec((string)w.Tag)); return; }
    foreach (TreeNode d in w.Nodes) Zbierz(d, wybrane);
  }

  void Odtworz() {
    // klucz: numer zapisu; wartosc: wybrane sciezki, null = caly zapis
    SortedDictionary<int, List<string>> plan = new SortedDictionary<int, List<string>>();
    foreach (TreeNode korzen in drzewo.Nodes) {
      int nr = int.Parse(korzen.Name);
      if (Caly(korzen)) { plan[nr] = null; continue; }
      List<string> wybrane = new List<string>();
      Zbierz(korzen, wybrane);
      if (wybrane.Count > 0) plan[nr] = wybrane;
    }
    if (plan.Count == 0) { MessageBox.Show("Najpierw kliknij \"Pokaż zawartość\" i zaznacz pliki lub foldery."); return; }
    string wskazany = WybierzFolder("Gdzie odtworzyć? Powstanie tam nowy podfolder.");
    if (wskazany == null) return;
    string cel = Path.Combine(wskazany, "Odtworzone_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
    Start(delegate {
      using (SafeFileHandle h = Naped.Otworz(false)) {
        List<ulong> zapisy = Naped.Zapisy(h);
        foreach (KeyValuePair<int, List<string>> p in plan) {
          if (p.Key > zapisy.Count) throw new Exception("Inna kaseta? Kliknij ponownie Pokaż zawartość.");
          string folder = Path.Combine(cel, "Zapis_" + p.Key.ToString("000"));
          Directory.CreateDirectory(folder);
          string args = "-x -v -f - --exclude \"" + ZNAK + "*\" -C " + Cytuj(folder);
          string plik = null;
          if (p.Value != null) {
            plik = Path.GetTempFileName();
            File.WriteAllLines(plik, p.Value.ToArray(), Encoding.Default);
            args += " -T " + Cytuj(plik);
          }
          try {
            Pisz("Odtwarzam z zapisu nr " + p.Key + "...");
            Naped.IdzDo(h, zapisy[p.Key - 1]);
            Przekaz(h, args, null);
          } finally { if (plik != null) File.Delete(plik); }
        }
        Pisz("Odtworzone pliki są w: " + cel);
      }
    });
  }

  void Skasuj() {
    int razem = drzewo.Nodes.Count, pierwszy = 0;
    foreach (TreeNode korzen in drzewo.Nodes) {
      int nr = int.Parse(korzen.Name);
      List<string> czesc = new List<string>();
      Zbierz(korzen, czesc);
      bool caly = Caly(korzen);
      if (caly && pierwszy == 0) pierwszy = nr;
      // dozwolone tylko cale zapisy tworzace koncowke tasmy
      if ((!caly && czesc.Count > 0) || (!caly && pierwszy != 0)) { pierwszy = -1; break; }
    }
    if (pierwszy <= 0) {
      MessageBox.Show("Z taśmy można skasować tylko całe zapisy od wybranego do ostatniego.\n\n" +
        "Zaznacz pole przy dacie zapisu oraz przy wszystkich zapisach po nim. " +
        "Pojedynczych plików ani zapisów ze środka usunąć się nie da. Nic nie skasowano.");
      return;
    }
    string co = pierwszy == razem ? "zapis: " + drzewo.Nodes[razem - 1].Text
      : "zapisy od: " + drzewo.Nodes[pierwszy - 1].Text + " do: " + drzewo.Nodes[razem - 1].Text;
    if (MessageBox.Show("Skasować bezpowrotnie " + co + "?", "Uwaga", MessageBoxButtons.YesNo,
        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
    Dictionary<int, List<string>> oczekiwane = new Dictionary<int, List<string>>(spisy);
    drzewo.Nodes.Clear();
    Start(delegate {
      using (SafeFileHandle h = Naped.Otworz(true)) {
        if (Naped.Info(h).Zabezpieczona != 0) throw new Exception("Kaseta jest zabezpieczona przed zapisem.");
        List<ulong> zapisy = Naped.Zapisy(h);
        if (zapisy.Count != razem) throw new Exception("Taśma różni się od listy. Kliknij Pokaż zawartość. Nic nie skasowano.");
        Pisz("Sprawdzam, czy to ta sama kaseta...");
        for (int nr = pierwszy; nr <= razem; nr++) {
          List<string> nazwy = new List<string>();
          try {
            Naped.IdzDo(h, zapisy[nr - 1]);
            Przekaz(h, "-t -f -", nazwy);
          } catch (Exception e) { Pisz("Zapis nr " + nr + " niepełny: " + e.Message); }
          if (string.Join("\n", nazwy.ToArray()) != string.Join("\n", oczekiwane[nr].ToArray()))
            throw new Exception("Zawartość różni się od listy. Kliknij Pokaż zawartość. Nic nie skasowano.");
        }
        Naped.IdzDo(h, zapisy[pierwszy - 1]);
        Naped.Utnij(h);
        Pisz("Skasowano " + co + ".");
        Pisz("Wolne na kasecie: ok. " + (Naped.Info(h).Wolne / 1000000000L) + " GB");
      }
    });
  }

  void Wysun() {
    using (SafeFileHandle h = Naped.Otworz(false)) Naped.Wysun(h);
  }

  [STAThread]
  static void Main() {
    if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
      ProcessStartInfo p = new ProcessStartInfo(Application.ExecutablePath);
      p.Verb = "runas";
      p.UseShellExecute = true;
      try { Process.Start(p); } catch (Win32Exception) { }
      return;
    }
    bool nowy;
    using (Mutex m = new Mutex(true, "TasmaLTO", out nowy)) {
      if (!nowy) { MessageBox.Show("Program już działa."); return; }
      Application.EnableVisualStyles();
      Application.Run(new Okno());
    }
  }
}
