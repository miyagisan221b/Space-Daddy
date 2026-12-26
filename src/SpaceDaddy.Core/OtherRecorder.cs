using System.Globalization;

namespace SpaceDaddy.Core;

/// <summary>
/// A small script that notes how hard a Linux PC is working, so its history has no holes while this PC is off.
/// It's the one thing Space Daddy ever puts on another PC, and only when someone asks for it. It needs no admin rights there.
/// </summary>
public static class OtherRecorder
{
    /// <summary>How many days it holds on to, for a PC that hasn't been collected from in a while.</summary>
    public const int HoldsDays = 30;

    private const string Fine = "SPACE FINE";
    private const string End = "SPACE END";
    private static readonly TimeSpan LongestJob = TimeSpan.FromSeconds(60);

    private const string Places = """
        LC_ALL=C; export LC_ALL
        home="$HOME/.local/share/space-daddy"
        unit="$HOME/.config/systemd/user/space-daddy.service"
        : "${XDG_RUNTIME_DIR:=/run/user/$(id -u)}"; export XDG_RUNTIME_DIR

        """;

    // Whole numbers only, because sh has no others: 193 is 19.3%.
    internal const string Script = """
        #!/bin/sh
        # Space Daddy's recorder. Once a minute it notes how busy the CPU, GPU and memory were, in the minutes folder beside it.
        # To remove it, turn off Keep history for this PC in Space Daddy. Or by hand:
        #   systemctl --user disable --now space-daddy && rm -r ~/.local/share/space-daddy ~/.config/systemd/user/space-daddy.service

        """ + OtherVitals.Look + """
        umask 077
        cd "${0%/*}" || exit 1
        mkdir -p minutes || exit 1
        rest=0; every=${SPACE_EVERY:-10}
        clear_minute() { cs=0; cn=0; cp=0; gs=0; gn=0; gp=0; ms=0; mn=0; mp=0; mb=; }
        pair() { [ "$2" -gt 0 ] && { a=$(($1 / $2)); echo "$((a / 10)).$((a % 10)),$(($3 / 10)).$(($3 % 10))"; } || echo ,; }
        save() {
          file="minutes/${minute%% *}.csv"
          if [ ! -e "$file" ]; then
            echo HEADER >"$file"
            find minutes -name '????-??-??.csv' -mtime +HOLDS -exec rm -f {} +
          fi
          echo "$minute,$(pair $cs $cn $cp),$(pair $gs $gn $gp),$(pair $ms $mn $mp),$mb" >>"$file"
        }
        minute=; last=0; clear_minute
        while :; do
          look
          now=$(date -u '+%Y-%m-%d %H:%M')
          if [ "$now" != "$minute" ]; then
            [ -n "$minute" ] && save
            minute=$now; clear_minute
          fi
          if [ "$last" -gt 0 ] && [ "$all" -gt "$last" ] && [ "$used" -ge "$was" ]; then
            v=$(((used - was) * 1000 / (all - last))); [ $v -gt 1000 ] && v=1000
            cs=$((cs + v)); cn=$((cn + 1)); [ $v -gt $cp ] && cp=$v
          fi
          was=$used; last=$all
          if [ "$total" -gt 0 ]; then
            v=$(((total - free) * 1000 / total)); mb=$((total / 1024))
            ms=$((ms + v)); mn=$((mn + 1)); [ $v -gt $mp ] && mp=$v
          fi
          most=
          i=0
          for g in $gpus; do
            i=$((i + 1)); gpu "$g" $i
            case $busy in Z|-) ;; *) [ "$busy" -gt "${most:--1}" ] && most=$busy;; esac
          done
          if [ -n "$most" ]; then
            v=$((most * 10)); [ $v -gt 1000 ] && v=1000
            gs=$((gs + v)); gn=$((gn + 1)); [ $v -gt $gp ] && gp=$v
          fi
          sleep "$every"
        done
        """;

    private const string Service = """
        [Unit]
        Description=Space Daddy recorder (notes how busy this PC is)

        [Service]
        ExecStart=/bin/sh %h/.local/share/space-daddy/recorder.sh
        Restart=on-failure
        RestartSec=30
        Nice=10

        [Install]
        WantedBy=default.target
        """;

    // Staying on after you sign out is a setting of the account, so it's only put back if this is what changed it.
    private const string Install = """
        command -v systemctl >/dev/null && [ -d "$XDG_RUNTIME_DIR" ] || { echo "SPACE NO SYSTEMD"; exit; }
        umask 077
        mkdir -p "$home" "${unit%/*}" || { echo "SPACE NO FOLDER"; exit; }
        cat >"$home/recorder.sh" <<'SPACE_DADDY_FILE'
        SCRIPT
        SPACE_DADDY_FILE
        cat >"$unit" <<'SPACE_DADDY_FILE'
        SERVICE
        SPACE_DADDY_FILE
        me=$(id -un)
        if [ "$(loginctl show-user "$me" -p Linger --value 2>/dev/null)" != yes ] && [ ! -e "/var/lib/systemd/linger/$me" ]; then
          if loginctl --no-ask-password enable-linger >/dev/null 2>&1; then : >"$home/linger"; else rm -f "$home/recorder.sh" "$unit"; rmdir "$home" 2>/dev/null; echo "SPACE NO LINGER"; exit; fi
        fi
        systemctl --user daemon-reload >/dev/null 2>&1
        systemctl --user enable space-daddy.service >/dev/null 2>&1
        systemctl --user restart space-daddy.service >/dev/null 2>&1
        sleep 1
        [ "$(systemctl --user is-active space-daddy.service)" = active ] && echo "SPACE FINE" || echo "SPACE NOT RUNNING"
        """;

    // Only ever removes files by the names it gave them.
    private const string Uninstall = """
        systemctl --user disable --now space-daddy.service >/dev/null 2>&1
        rm -f "$unit"
        systemctl --user daemon-reload >/dev/null 2>&1
        if [ -e "$home/linger" ]; then loginctl --no-ask-password disable-linger >/dev/null 2>&1; fi
        rm -f "$home/recorder.sh" "$home/linger" "$home"/minutes/????-??-??.csv
        rmdir "$home/minutes" "$home" 2>/dev/null
        [ -e "$home/recorder.sh" ] || [ -e "$unit" ] || echo "SPACE FINE"
        """;

    private const string Collect = """
        for f in "$home"/minutes/????-??-??.csv; do
          day=${f##*/}; day=${day%.csv}
          [ -e "$f" ] && [ ! "$day" \< "SINCE" ] && cat "$f"
        done
        [ "$(systemctl --user is-active space-daddy.service 2>/dev/null)" = active ] && echo "SPACE FINE"
        echo "SPACE END"
        """;

    /// <summary>Puts the recorder on another PC and starts it. Doing it again just brings it up to date.</summary>
    /// <exception cref="OtherPcException">It couldn't be reached, or can't run one. Then nothing is left behind.</exception>
    public static async Task TurnOnAsync(string pc, CancellationToken cancel = default)
    {
        var said = await RunAsync(pc, InstallScript(), cancel).ConfigureAwait(false);
        if (said.Contains(Fine, StringComparison.Ordinal)) return;
        if (said.Contains("SPACE NOT RUNNING", StringComparison.Ordinal)) await RunAsync(pc, Places + Uninstall, cancel).ConfigureAwait(false);
        throw new OtherPcException(said.Contains("NO SYSTEMD", StringComparison.Ordinal) ? $"{pc} doesn't use systemd, so it can't keep its own history. Its live readings still work."
            : said.Contains("NO LINGER", StringComparison.Ordinal) ? $"{pc} won't keep anything running once you've signed out. Run sudo loginctl enable-linger there once, then try again."
            : said.Contains("SPACE ", StringComparison.Ordinal) ? $"The recorder wouldn't start on {pc}, so it was taken off again."
            : OtherPcException.NotLinux(pc).Message);
    }

    /// <summary>Stops the recorder and takes it off again, along with the minutes it was holding. Collect those first.</summary>
    /// <exception cref="OtherPcException">It couldn't be reached.</exception>
    public static async Task TurnOffAsync(string pc, CancellationToken cancel = default)
    {
        if (!(await RunAsync(pc, Places + Uninstall, cancel).ConfigureAwait(false)).Contains(Fine, StringComparison.Ordinal)) throw new OtherPcException($"The recorder couldn't be taken off {pc}.");
    }

    /// <summary>Gets the minutes noted since a time.</summary>
    /// <returns>The minutes, and whether the recorder is still running there.</returns>
    /// <exception cref="OtherPcException">It couldn't be reached, or stopped part-way.</exception>
    public static async Task<(IReadOnlyList<Stretch> Minutes, bool IsRunning)> CollectAsync(string pc, DateTime? since, CancellationToken cancel = default) =>
        Read(pc, await RunAsync(pc, Places + Collect.Replace("SINCE", (since ?? DateTime.UnixEpoch).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), cancel).ConfigureAwait(false), since);

    internal static (IReadOnlyList<Stretch> Minutes, bool IsRunning) Read(string pc, string said, DateTime? since)
    {
        var lines = said.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        // Without the end, the newest ones may be missing and would never be asked for again.
        if (!lines.Contains(End)) throw OtherPcException.NoAnswer(pc);
        return ([.. lines.Select(VitalsStore.Read).OfType<Stretch>().Where(m => since is null || m.Start > since)], lines.Contains(Fine));
    }

    internal static string InstallScript() => (Places + Install).ReplaceLineEndings("\n")
        .Replace("SCRIPT\n", Script.Replace("HEADER", VitalsStore.Header).Replace("HOLDS", $"{HoldsDays}").ReplaceLineEndings("\n") + "\n").Replace("SERVICE\n", Service.ReplaceLineEndings("\n") + "\n");

    private static async Task<string> RunAsync(string pc, string script, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(LongestJob);
        try
        {
            return await Ssh.AskAsync(pc, OtherPc.InPlainShell(script), (answer, stop) => new StreamReader(answer).ReadToEndAsync(stop), limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw OtherPcException.NoAnswer(pc);
        }
    }
}
