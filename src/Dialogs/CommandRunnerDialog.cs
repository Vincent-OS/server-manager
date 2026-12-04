using System.Text;

using Porta.Pty;

using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace ServerManager.Dialogs;

/// <summary>
/// Minimal VT100-ish screen: keeps a character grid + cursor so full-screen
/// TUIs (nmtui, ...) render correctly instead of piling up raw escape codes.
/// </summary>
internal sealed class AnsiScreen
{
	private char[,] _cells;
	private int _cx, _cy;

	public int Cols { get; private set; }
	public int Rows { get; private set; }

	public AnsiScreen(int cols, int rows)
	{
		Cols = cols;
		Rows = rows;
		_cells = new char[rows, cols];
		Clear();
	}

	public void Clear()
	{
		for (int y = 0; y < Rows; y++)
			for (int x = 0; x < Cols; x++)
				_cells[y, x] = ' ';
		_cx = 0;
		_cy = 0;
	}

	public void Feed(string s)
	{
		int i = 0;
		while (i < s.Length)
		{
			char c = s[i];
			if (c == '\x1b')
			{
				i = FeedEscape(s, i);
				continue;
			}
			switch (c)
			{
				case '\r': _cx = 0; break;
				case '\n': LineFeed(); break;
				case '\b': if (_cx > 0) _cx--; break;
				case '\t': _cx = Math.Min(Cols - 1, (_cx / 8 + 1) * 8); break;
				default:
					if (c >= ' ')
					{
						if (_cx >= Cols) { _cx = 0; LineFeed(); }
						_cells[_cy, _cx] = c;
						_cx++;
					}
					break;
			}
			i++;
		}
	}

	private int FeedEscape(string s, int i)
	{
		if (i + 1 >= s.Length) return s.Length;
		if (s[i + 1] == '[') // CSI
		{
			int j = i + 2;
			var paramStr = new StringBuilder();
			while (j < s.Length && (s[j] == '?' || s[j] == '>' || char.IsDigit(s[j]) || s[j] == ';' || s[j] == ' '))
			{
				paramStr.Append(s[j]);
				j++;
			}
			if (j >= s.Length) return s.Length;
			char finalByte = s[j];
			HandleCsi(paramStr.ToString(), finalByte);
			return j + 1;
		}
		if (s[i + 1] == ']') // OSC: skip until BEL or ESC\
		{
			int j = i + 2;
			while (j < s.Length && s[j] != '\x07' && !(s[j] == '\x1b' && j + 1 < s.Length && s[j + 1] == '\\'))
				j++;
			return j < s.Length && s[j] == '\x07' ? j + 1 : Math.Min(s.Length, j + 2);
		}
		return i + 2; // other two-char escape
	}

	private void HandleCsi(string paramStr, char finalByte)
	{
		var parts = paramStr.TrimStart('?', '>').Split(';', StringSplitOptions.RemoveEmptyEntries);
		int[] p = parts.Select(x => int.TryParse(x, out var v) ? v : 0).ToArray();
		int p0 = p.Length > 0 && p[0] > 0 ? p[0] : 1;
		int p1 = p.Length > 1 && p[1] > 0 ? p[1] : 1;

		switch (finalByte)
		{
			case 'H':
			case 'f':
				_cy = Math.Clamp(p0 - 1, 0, Rows - 1);
				_cx = Math.Clamp(p1 - 1, 0, Cols - 1);
				break;
			case 'A': _cy = Math.Clamp(_cy - p0, 0, Rows - 1); break;
			case 'B': _cy = Math.Clamp(_cy + p0, 0, Rows - 1); break;
			case 'C': _cx = Math.Clamp(_cx + p0, 0, Cols - 1); break;
			case 'D': _cx = Math.Clamp(_cx - p0, 0, Cols - 1); break;
			case 'G': _cx = Math.Clamp(p0 - 1, 0, Cols - 1); break;
			case 'd': _cy = Math.Clamp(p0 - 1, 0, Rows - 1); break;
			case 'J':
				if (p.Length == 0 || p[0] == 2 || p[0] == 3) Clear();
				else if (p[0] == 0)
					for (int y = _cy; y < Rows; y++)
						for (int x = y == _cy ? _cx : 0; x < Cols; x++)
							_cells[y, x] = ' ';
				break;
			case 'K':
				for (int x = _cx; x < Cols; x++) _cells[_cy, x] = ' ';
				break;
			default:
				break; // SGR (m), mode set/reset (h/l), etc: ignored
		}
	}

	internal static bool EndsCompleteEscape(string s, int escIndex)
	{
		if (escIndex + 1 >= s.Length) return false;
		char c = s[escIndex + 1];
		if (c == '[') // CSI: complete when a final byte (0x40-0x7E) appears
		{
			for (int i = escIndex + 2; i < s.Length; i++)
				{
					char f = s[i];
					if (f >= '@' && f <= '~') return true;
				}
				return false;
		}
		if (c == ']') // OSC: complete on BEL or ESC\
		{
			for (int i = escIndex + 2; i < s.Length; i++)
				{
					if (s[i] == '\x07') return true;
					if (s[i] == '\x1b' && i + 1 < s.Length && s[i + 1] == '\\') return true;
				}
				return false;
		}
		return true; // two-char escape
	}

	private void LineFeed()
	{
		if (_cy >= Rows - 1)
		{
			for (int y = 0; y < Rows - 1; y++)
				for (int x = 0; x < Cols; x++)
					_cells[y, x] = _cells[y + 1, x];
			for (int x = 0; x < Cols; x++)
				_cells[Rows - 1, x] = ' ';
		}
		else
		{
			_cy++;
		}
	}

	public string Render()
	{
		var sb = new StringBuilder(Rows * (Cols + 1));
		for (int y = 0; y < Rows; y++)
		{
			var line = new char[Cols];
			for (int x = 0; x < Cols; x++)
				line[x] = _cells[y, x];
			sb.Append(line).Append('\n');
		}
		return sb.ToString();
	}
}

/// <summary>
/// Modal dialog that runs a shell command inside a PTY and renders its live
/// output (full-screen TUIs included). Keystrokes are forwarded to the PTY
/// (e.g. to answer a sudo password prompt). When the process exits, the exit
/// code is shown and the dialog closes itself, returning to the caller.
/// </summary>
public class CommandRunnerDialog : Dialog
{
	private const int ScreenCols = 120;
	private const int ScreenRows = 40;

	private readonly string _command;
	private readonly TextView _output;
	private readonly AnsiScreen _screen = new(ScreenCols, ScreenRows);
	private IPtyConnection? _terminal;
	private readonly StringBuilder _pending = new();
	private CancellationTokenSource? _readerCts;

	public CommandRunnerDialog(string title, string command)
	{
		_command = command;
		Title = title;
		Width = Dim.Percent(90);
		Height = Dim.Percent(85);

		_output = new TextView
		{
			X = 0,
			Y = 0,
			Width = Dim.Fill(),
			Height = Dim.Fill(),
			ReadOnly = true,
			WordWrap = false,
			CanFocus = true,
		};
		Add(_output);

		_output.KeyDown += (s, key) =>
		{
			if (SendKey(key))
			{
				key.Handled = true;
			}
		};

		Disposing += (s, e) =>
		{
			_readerCts?.Cancel();
			try { _terminal?.Dispose(); } catch { }
		};

		_ = StartAsync();
	}

	private async Task StartAsync()
	{
		_screen.Feed("$ " + _command + "\n");
		Render();
		try
		{
			_terminal = await PtyProvider.SpawnAsync(new PtyOptions
			{
				Name = Title.ToString() ?? "command",
				Cols = ScreenCols,
				Rows = ScreenRows,
				Cwd = Environment.CurrentDirectory,
				App = "/bin/sh",
				CommandLine = new[] { "-c", _command },
			}, CancellationToken.None);

			_terminal.ProcessExited += (s, e) => OnProcessExited(e.ExitCode);

			_readerCts = new CancellationTokenSource();
			_ = Task.Run(() => ReadLoopAsync(_readerCts.Token));
		}
		catch (Exception ex)
		{
			_screen.Feed("Failed to start command: " + ex.Message + "\n");
			Render();
			CloseSoon();
		}
	}

	private async Task ReadLoopAsync(CancellationToken ct)
	{
		var buffer = new byte[8192];
		try
		{
			while (!ct.IsCancellationRequested && _terminal is { } terminal)
			{
				int n = await terminal.ReaderStream.ReadAsync(buffer, ct);
				if (n <= 0) break;
				_pending.Append(Encoding.UTF8.GetString(buffer, 0, n));
				// Feed only up to the last complete chunk; keep a possible partial
				// escape sequence for the next read.
				var text = _pending.ToString();
				int safe = text.LastIndexOf('\x1b');
				if (safe > 0 && !AnsiScreen.EndsCompleteEscape(text, safe))
				{
					_pending.Clear();
					_pending.Append(text.Substring(safe));
					text = text.Substring(0, safe);
				}
				else
				{
					_pending.Clear();
				}
				_screen.Feed(text);
				Render();
			}
		}
		catch
		{
			// Stream closed / process gone: nothing more to read.
		}
	}

	private void OnProcessExited(int exitCode)
	{
		_screen.Feed("\n[process exited with code " + exitCode + "]\n");
		Render();
		CloseSoon();
	}

	private void CloseSoon()
	{
		void Close()
		{
			_readerCts?.Cancel();
			try { _terminal?.Dispose(); } catch { }
			RequestStop();
		}

		if (App is { } app)
		{
			// Give the user a moment to read the last screen, then return to the caller.
			app.Invoke(() => Application.AddTimeout(TimeSpan.FromSeconds(2), () =>
			{
				Close();
				return false;
			}));
		}
		else
		{
			Close();
		}
	}

	private bool SendKey(Key key)
	{
		if (_terminal is null) return false;

		string s;
		if (key == Key.Enter) s = "\r";
		else if (key == Key.Backspace) s = "\x7f";
		else if (key == Key.Tab) s = "\t";
		else if (key == Key.Esc) s = "\x1b";
		else if (key.TryGetPrintableRune(out var rune)) s = rune.ToString();
		else return false;

		var bytes = Encoding.UTF8.GetBytes(s);
		_terminal.WriterStream.Write(bytes, 0, bytes.Length);
		return true;
	}

	private void Render()
	{
		void DoRender()
		{
			_output.Text = _screen.Render();
			_output.MoveEnd();
		}

		if (App is { } app) app.Invoke(DoRender);
		else DoRender();
	}

}
