// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Cli.Doctor;

/// <summary>
///   Runs the registered checks in order, renders the findings by section and applies the fixes the user selects.
///   Exit code 1 when any finding failed, otherwise 0.
/// </summary>
public sealed class DoctorRegistry(string subtitle, TextWriter? output = null) {
  private readonly List<IDoctorCheck> _checks = [];

  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "The Windows and Linux doctor commands expose their registries so tests can see which checks run.")]
  public IReadOnlyList<IDoctorCheck> Checks => _checks;

  private bool Interactive => output is null && CliOutput.IsInteractive;

  public DoctorRegistry Add(IDoctorCheck check) {
    _checks.Add(check);
    return this;
  }

  public async Task<int> RunAsync(bool fix, bool assumeYes, CancellationToken ct) {
    var console = CliOutput.CreateConsole(output);
    CliOutput.WriteBanner(console, subtitle);

    var findings = await CollectWithStatusAsync(console, ct).ConfigureAwait(false);
    Render(console, findings);

    var fixable = findings.Where(static finding =>
      finding.FixAsync is not null && finding.Severity is DoctorSeverity.Warn or DoctorSeverity.Fail).ToArray();
    if (await MaybeApplyFixesAsync(console, fixable, fix, assumeYes, ct).ConfigureAwait(false)) {
      console.WriteLine();
      findings = await CollectWithStatusAsync(console, ct).ConfigureAwait(false);
      console.MarkupLine($"[{ACCENT}]AFTER FIXES[/]");
      console.WriteLine();
      Render(console, findings);
    }

    return findings.Any(static finding => finding.Severity == DoctorSeverity.Fail) ? 1 : 0;
  }

  public async Task<IReadOnlyList<DoctorFinding>> CollectAsync(Action<string>? reportStatus, CancellationToken ct) {
    var findings = new List<DoctorFinding>();
    foreach (var check in _checks) {
      reportStatus?.Invoke(check.Status);
      try { findings.AddRange(await check.RunAsync(ct).ConfigureAwait(false)); }
      catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) {
        // One broken check must not hide the others.
        findings.Add(new DoctorFinding("DOCTOR", check.Status, DoctorSeverity.Fail, "this check could not finish",
          Code: ErrorReporter.Classify(error)));
      }
    }

    return findings;
  }

  private async Task<IReadOnlyList<DoctorFinding>> CollectWithStatusAsync(IAnsiConsole console,
    CancellationToken ct) {
    if (!Interactive) {
      return await CollectAsync(null, ct).ConfigureAwait(false);
    }

    IReadOnlyList<DoctorFinding> findings = [];
    await console.Status()
      .Spinner(Spinner.Known.Dots)
      .SpinnerStyle(Style.Parse(ACCENT))
      .StartAsync("Checking environment...", async context =>
      {
        findings = await CollectAsync(status => context.Status(status), ct).ConfigureAwait(false);
      }).ConfigureAwait(false);
    return findings;
  }

  private async Task<bool> MaybeApplyFixesAsync(IAnsiConsole console, DoctorFinding[] fixable, bool fixFlag,
    bool assumeYes, CancellationToken ct) {
    if (fixable.Length == 0) {
      if (fixFlag) {
        console.MarkupLine("[green]✓ No fixable issues found.[/]");
      }

      return false;
    }

    if (!fixFlag &&
        !Interactive) {
      return false;
    }

    DoctorFinding[] selected;
    if (fixFlag && (assumeYes || !Interactive)) {
      selected = fixable;
    }
    else {
      console.WriteLine();
      if (!fixFlag &&
          !CliOutput.Confirm($"Found {fixable.Length} fixable issue(s). Select fixes to apply now?", false, false)) {
        return false;
      }

      selected = PromptFixSelection(fixable);
    }

    if (selected.Length == 0) {
      console.MarkupLine("[dim]No fixes selected.[/]");
      return false;
    }

    await ExecuteFixesAsync(console, selected, ct).ConfigureAwait(false);
    return true;
  }

  private static DoctorFinding[] PromptFixSelection(DoctorFinding[] fixable) {
    var prompt = new MultiSelectionPrompt<DoctorFinding>()
      .Title($"[{ACCENT}]Select fixes to apply:[/]")
      .NotRequired()
      .InstructionsText($"[dim](Press [{ACCENT}]<space>[/] to toggle, [green]<enter>[/] to confirm)[/]")
      .HighlightStyle(Style.Parse(ACCENT))
      .UseConverter(static item => $"{item.Name}: {item.FixDescription}");

    foreach (var item in fixable) {
      prompt.AddChoice(item);
      prompt.Select(item);
    }

    return [.. AnsiConsole.Prompt(prompt)];
  }

  private async Task ExecuteFixesAsync(IAnsiConsole console, DoctorFinding[] selected, CancellationToken ct) {
    if (!Interactive) {
      foreach (var finding in selected) {
        await finding.FixAsync!(ct).ConfigureAwait(false);
        console.MarkupLine($"[green]✓ Fixed[/] [{COMMAND}]{Markup.Escape(finding.Name)}[/]");
      }

      return;
    }

    await console.Status()
      .Spinner(Spinner.Known.Dots)
      .SpinnerStyle(Style.Parse(ACCENT))
      .StartAsync("Applying fixes...", async context =>
      {
        foreach (var finding in selected) {
          context.Status($"Fixing {finding.Name}...");
          await finding.FixAsync!(ct).ConfigureAwait(false);
          console.MarkupLine($"[green]✓ Fixed[/] [{COMMAND}]{Markup.Escape(finding.Name)}[/]");
        }
      }).ConfigureAwait(false);
  }

  private static void Render(IAnsiConsole console, IReadOnlyList<DoctorFinding> findings) {
    foreach (var group in findings.GroupBy(static finding => finding.Section, StringComparer.Ordinal)) {
      console.MarkupLine($"[{ACCENT}]{Markup.Escape(group.Key)}[/]");
      var grid = new Grid();
      grid.AddColumn(new GridColumn { Padding = new Padding(2, 0, 1, 0), NoWrap = true });
      grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 2, 0), NoWrap = true });
      grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });

      foreach (var finding in group) {
        var (symbol, detailStyle) = finding.Severity switch {
          DoctorSeverity.Ok => ("[green]✓[/]", "white"),
          DoctorSeverity.Warn => ("[yellow]![/]", "yellow"),
          DoctorSeverity.Fail => ("[red]✗[/]", "red"),
          var _ => ("[dim]·[/]", "dim")
        };
        var fixTag = finding.FixAsync is not null && finding.Severity is DoctorSeverity.Warn or DoctorSeverity.Fail
          ? " [dim](fixable)[/]"
          : string.Empty;
        var codeTag = finding.Code is { } code ? $" [dim]{ErrorCatalog.CodeText(code)}[/]" : string.Empty;
        grid.AddRow(
          new Markup(symbol),
          new Markup($"[{COMMAND}]{Markup.Escape(finding.Name)}[/]"),
          new Markup($"[{detailStyle}]{Markup.Escape(finding.Details)}[/]{codeTag}{fixTag}"));
      }

      console.Write(grid);
      console.WriteLine();
    }

    if (findings.Any(static finding => finding.Code is not null)) {
      console.MarkupLine($"[dim]Look up PFW codes at {Markup.Escape(ErrorReporter.WIKI_URL)}[/]");
    }

    var failures = findings.Count(static finding => finding.Severity == DoctorSeverity.Fail);
    var warnings = findings.Count(static finding => finding.Severity == DoctorSeverity.Warn);
    if (failures > 0) {
      console.MarkupLine($"[red]✗ {failures} check(s) failed, {warnings} warning(s).[/]");
    }
    else if (warnings > 0) {
      console.MarkupLine($"[yellow]! {warnings} warning(s) found.[/]");
    }
    else {
      console.MarkupLine("[green]✓ All checks passed.[/]");
    }
  }
}
