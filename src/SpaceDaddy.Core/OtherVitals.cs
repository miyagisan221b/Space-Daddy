using System.Globalization;

namespace SpaceDaddy.Core;

/// <summary>Reads how hard a Linux PC is working, over SSH. It only looks, and stops as soon as the connection closes.</summary>
public static class OtherVitals
{
    private const string Hello = "SPACE";
    private static readonly TimeSpan LongestHello = TimeSpan.FromSeconds(15);

    /// <summary>A PC that says nothing for this long has gone.</summary>
    public static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(10);

    // Plain sh, so it works on any Linux PC. Reading one of these files starts no other program, which keeps it cheap.
    // A graphics card that's asleep is never asked anything, because asking could wake it.
    // One with nothing to do is left alone for a few rounds ($rest), because asking all the time could stop it from going to sleep.
    internal const string Look = """
        exec 2>/dev/null
        LC_ALL=C; export LC_ALL
        gpus=
        for d in /sys/class/drm/card*/device; do
          [ -e "$d/gpu_busy_percent" ] && gpus="$gpus a:$(readlink -f "$d")"
        done
        for d in /proc/driver/nvidia/gpus/*; do
          [ -d "$d" ] && gpus="$gpus n:/sys/bus/pci/devices/${d##*/}"
        done
        gpu() {
          state=; busy=
          read -r state <"${1#?:}/power/runtime_status"
          case $state in suspended|suspending) busy=Z; return;; esac
          eval "left=\${left_$2:-0}"
          if [ "$left" -gt 0 ]; then eval "left_$2=$((left - 1))"; busy=0; return; fi
          case $1 in
            a:*) read -r busy <"${1#a:}/gpu_busy_percent";;
            n:*) busy=$(timeout 3 nvidia-smi -i "${1##*/}" --query-gpu=utilization.gpu --format=csv,noheader,nounits);;
          esac
          case $busy in ''|*[!0-9]*) busy=-;; esac
          control=
          [ "$busy" = 0 ] && read -r control <"${1#?:}/power/control" && [ "$control" = auto ] && eval "left_$2=$rest"
        }
        look() {
          read -r _ u n s i w q f t _ </proc/stat
          used=$((u+n+s+q+f+t)); all=$((used+i+w)); total=0; free=0
          while read -r k v _; do
            case $k in MemTotal:) total=$v;; MemAvailable:) free=$v; break;; esac
          done </proc/meminfo
          # Very old systems don't say what's available, and that isn't the same as full.
          [ "$free" -gt 0 ] || total=0
        }

        """;

    private const string Live = """
        name() {
          d=${1#?:}
          case $1 in n:*) sed -n 's/^Model:[[:space:]]*//p' "/proc/driver/nvidia/gpus/${d##*/}/information"; return;; esac
          read -r v <"$d/vendor"; read -r p <"$d/device"
          for ids in /usr/share/misc/pci.ids /usr/share/hwdata/pci.ids; do
            [ -e "$ids" ] && awk -v v="${v#0x}" -v p="${p#0x}" '/^[0-9a-f]/ { on = $1 == v } on && /^\t[^\t]/ && $1 == p { sub(/^\t[0-9a-f]+ +/, ""); print; exit }' "$ids" && return
          done
        }
        echo SPACE
        for g in $gpus; do echo "G $(name "$g")"; done
        pause=1; rest=4
        while :; do
          look
          line="V $used $all $total $free"
          i=0
          for g in $gpus; do i=$((i + 1)); gpu "$g" $i; line="$line $busy"; done
          echo "$line" || exit
          sleep $pause
          pause=2
        done
        """;

    /// <summary>Hands over a reading every two seconds until it's cancelled or something goes wrong. The first has no CPU, because that takes two looks.</summary>
    /// <exception cref="OtherPcException">It can't be reached, or it stopped answering.</exception>
    public static async Task WatchAsync(string pc, Action<Vitals> seen, CancellationToken cancel)
    {
        var hasAnswered = await Ssh.AskAsync(pc, OtherPc.InPlainShell(Look + Live), (answer, stop) => ListenAsync(pc, answer, seen, stop), cancel).ConfigureAwait(false);
        throw hasAnswered ? OtherPcException.NoAnswer(pc) : OtherPcException.NotLinux(pc);
    }

    /// <returns>False when nothing that came back made sense.</returns>
    internal static async Task<bool> ListenAsync(string pc, Stream answer, Action<Vitals> seen, CancellationToken cancel)
    {
        using var lines = new StreamReader(answer);
        var reader = new Reader();
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        silence.CancelAfter(LongestHello);
        try
        {
            while (await lines.ReadLineAsync(silence.Token).ConfigureAwait(false) is { } line)
            {
                if (reader.Take(line, DateTimeOffset.Now) is not { } reading) continue;
                silence.CancelAfter(LongestSilence);
                seen(reading);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw OtherPcException.NoAnswer(pc);
        }
        return reader.HasStarted;
    }

    internal sealed class Reader
    {
        private readonly List<string> _gpus = [];
        private (long Used, long All)? _last;

        public bool HasStarted { get; private set; }

        /// <summary>Null when the line isn't a reading.</summary>
        public Vitals? Take(string line, DateTimeOffset at)
        {
            // Something a PC's start-up script prints can come before this.
            if (!HasStarted)
            {
                HasStarted = line == Hello;
                return null;
            }
            if (line.StartsWith('G'))
            {
                _gpus.Add(NameFrom(line[1..].Trim(), _gpus.Count + 1));
                return null;
            }
            var parts = line.Split(' ');
            if (parts[0] != "V" || parts.Length != 5 + _gpus.Count) return null;
            var numbers = new long[4];
            for (var i = 0; i < numbers.Length; i++)
                if (!long.TryParse(parts[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
            var (used, all, total, free) = (numbers[0], numbers[1], numbers[2] * 1024, numbers[3] * 1024);
            double? cpu = _last is { } last && all > last.All ? Math.Clamp(100.0 * (used - last.Used) / (all - last.All), 0, 100) : null;
            _last = (used, all);
            return new(at, cpu, [.. _gpus.Select((name, i) => GpuFrom(name, parts[5 + i]))], total > 0 ? total - free : null, total > 0 ? total : null);
        }

        private static GpuVitals GpuFrom(string name, string busy) =>
            new(name, double.TryParse(busy, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) ? Math.Clamp(percent, 0, 100) : null, busy == "Z");

        // "Navi 48 [Radeon AI PRO R9700]" is the chip and then the name on the box.
        private static string NameFrom(string name, int number) =>
            name.IndexOf('[') is >= 0 and var start && name.LastIndexOf(']') is var end && end > start + 1 ? name[(start + 1)..end] : name.Length > 0 ? name : $"GPU {number}";
    }
}
