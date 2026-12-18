<#
.SYNOPSIS
  Checks the real built compact usage row placement, layout and progress offscreen with invented numeric fixtures.
.PARAMETER AssemblyPath
  Path to the built CopilotUsageMeter.Panel.Vsix.dll.
.PARAMETER VsRoot
  Visual Studio installation root, used only to resolve SDK assemblies.
.PARAMETER Widths
  Row widths in DIPs, exercised in both directions across the layout tiers.
.PARAMETER TurnCounts
  Recorded turn counts to exercise, including short and capped charts.
.PARAMETER Tolerance
  Allowed layout rounding error in DIPs.
.NOTES
  Read-only. Run in a fresh Windows PowerShell -STA process. No windows, accounts,
  history, settings or files are changed; no Visual Studio instance is accessed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AssemblyPath,
    [Parameter(Mandatory)][string]$VsRoot,
    [ValidateNotNullOrEmpty()][double[]]$Widths = @(280, 329, 330, 360, 394, 500, 559, 560, 626, 800, 1024),
    [ValidateNotNullOrEmpty()][int[]]$TurnCounts = @(0, 1, 4, 20, 25),
    [ValidateRange(0, 2)][double]$Tolerance = 0.1
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') { throw 'Run this script with powershell.exe -STA.' }
if (@($Widths | Where-Object { $_ -le 0 -or [double]::IsInfinity($_) -or [double]::IsNaN($_) }).Count) { throw 'Widths must be finite and positive.' }
if (@($TurnCounts | Where-Object { $_ -lt 0 }).Count) { throw 'TurnCounts must be non-negative.' }
$assemblyFile = (Resolve-Path $AssemblyPath).Path
$ide = Join-Path (Resolve-Path $VsRoot).Path 'Common7\IDE'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
public static class CompactLayoutAssemblyResolver
{
    public static string[] Directories;
    public static void Attach() { AppDomain.CurrentDomain.AssemblyResolve += Resolve; }
    public static void Detach() { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
    public static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name + ".dll";
        foreach (var directory in Directories)
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path)) return Assembly.LoadFrom(path);
        }
        return null;
    }
}
'@
[CompactLayoutAssemblyResolver]::Directories = @(
    (Split-Path $assemblyFile), (Join-Path $ide 'PublicAssemblies'), (Join-Path $ide 'PrivateAssemblies'), $ide
)
[CompactLayoutAssemblyResolver]::Attach()
try {
    $assembly = [Reflection.Assembly]::LoadFrom($assemblyFile)
    $viewType = $assembly.GetType('CopilotUsageMeter.Panel.Vsix.CompactUsageView', $true)
    foreach ($dependency in 'CopilotUsageMeter.Contracts.dll', 'CopilotUsageMeter.Client.dll') {
        $null = [Reflection.Assembly]::LoadFrom((Join-Path (Split-Path $assemblyFile) $dependency))
    }
    $flags = [Reflection.BindingFlags]'Instance,NonPublic'
    $contentField = $viewType.GetField('content', $flags)
    $send = [Action[object]]{ param($message) throw 'An offscreen layout check must not send commands.' }
    $fault = [Action[Exception]]{ param($exception) throw $exception }
    $checks = 0
    $integration = $assembly.GetType('CopilotUsageMeter.Panel.Vsix.ChatUsageIntegration', $true)
    $anchorMethod = $integration.GetMethod('WorkingSetAnchor', [Reflection.BindingFlags]'Static,NonPublic')
    if ($null -eq $anchorMethod) { throw 'The working-set placement resolver is missing.' }
    foreach ($layout in 'Legacy', 'Changes', 'Artifacts', 'UnrelatedArtifacts') {
        $root = New-Object Windows.Controls.StackPanel
        $workingSet = New-Object Windows.Controls.Border
        $workingSet.Height = 40
        $workingSet.Name = 'WorkingSet'
        $expected = $workingSet
        $container = $workingSet
        $header = $null
        if ($layout -eq 'Changes' -or $layout -eq 'Artifacts') {
            $content = New-Object Windows.Controls.StackPanel
            $header = New-Object Windows.Controls.Border
            $header.Height = 20
            $null = $content.Children.Add($header)
            $null = $content.Children.Add($workingSet)
            $changes = New-Object Windows.Controls.Border
            $changes.Name = 'ChangesPanel'
            $changes.Child = $content
            $expected = $changes
            $container = $changes
        }
        if ($layout -eq 'Artifacts' -or $layout -eq 'UnrelatedArtifacts') {
            $artifacts = New-Object Windows.Controls.StackPanel
            $artifacts.Name = 'SessionArtifacts'
            $null = $artifacts.Children.Add($container)
            $container = $artifacts
            if ($layout -eq 'Artifacts') { $expected = $artifacts }
        }
        $null = $root.Children.Add($container)
        $prompt = New-Object Windows.Controls.Border
        $prompt.Height = 30
        $null = $root.Children.Add($prompt)
        $anchorArguments = New-Object object[] 1
        $anchorArguments.SetValue($workingSet.PSObject.BaseObject, 0)
        $anchor = $anchorMethod.Invoke($null, $anchorArguments)
        if (-not [object]::ReferenceEquals($expected, $anchor)) { throw "Incorrect placement anchor for $layout." }
        $checks++
        $row = New-Object Windows.Controls.Border
        $row.Height = 24
        $parent = [Windows.Media.VisualTreeHelper]::GetParent($anchor)
        $parent.Children.Insert($parent.Children.IndexOf($anchor), $row)
        $root.Measure((New-Object Windows.Size(400, 1000)))
        $root.Arrange((New-Object Windows.Rect(0, 0, 400, $root.DesiredSize.Height)))
        $rowBottom = $row.TranslatePoint((New-Object Windows.Point(0, 24)), $root).Y
        if ($null -ne $header -and $rowBottom -gt $header.TranslatePoint((New-Object Windows.Point(0, 0)), $root).Y) {
            throw "Usage row is inside/below the Changes heading for $layout."
        }
        $checks++
        if ($layout -eq 'Changes' -or $layout -eq 'Artifacts') {
            $container.Visibility = [Windows.Visibility]::Collapsed
            $root.Measure((New-Object Windows.Size(400, 1000)))
            $root.Arrange((New-Object Windows.Rect(0, 0, 400, $root.DesiredSize.Height)))
            if ($row.ActualHeight -ne 24 -or $row.DesiredSize.Height -ne 24 -or
                $row.TranslatePoint((New-Object Windows.Point(0, 24)), $root).Y -gt $prompt.TranslatePoint((New-Object Windows.Point(0, 0)), $root).Y) {
                throw "Collapsing the artifacts hid or misplaced the usage row for $layout."
            }
            $checks++
        }
    }
    $sequence = @($Widths) + @($Widths | Sort-Object -Descending)
    foreach ($turnCount in $TurnCounts) {
        $now = [DateTimeOffset]::UtcNow
        $snapshot = New-Object CopilotUsageMeter.Contracts.UsageSnapshot
        $snapshot.Account.Status = 'available'
        $snapshot.Account.Allowance = 100000
        $snapshot.Account.Consumed = 17930
        $snapshot.Account.Remaining = 82070
        $snapshot.Account.AsOfUtc = $now
        $snapshot.Local.Status = 'available'
        $snapshot.Local.OverallCredits = 6157
        $snapshot.Local.RepositoryCredits = 6000
        $snapshot.Local.CurrentChat.Status = 'available'
        $snapshot.Local.CurrentChat.TotalCredits = 16
        $turns = @()
        for ($index = 0; $index -lt $turnCount; $index++) {
            $turn = New-Object CopilotUsageMeter.Contracts.CurrentChatTurnUsage
            $turn.TurnIndex = $index
            $turn.Credits = $index + 0.125
            $turn.TimestampUtc = $now.AddMinutes($index - $turnCount)
            $turns += $turn
        }
        $snapshot.Local.CurrentChat.Turns = $turns
        $view = [Activator]::CreateInstance($viewType, [object[]]@($send, $null, $fault))
        $view.Update($snapshot, $true, 'Connected', $null, $false)
        foreach ($width in $sequence) {
            $view.Width = $width
            $view.Measure((New-Object Windows.Size($width, 60)))
            $view.Arrange((New-Object Windows.Rect(0, 0, $width, 60)))
            $view.UpdateLayout()
            $content = $contentField.GetValue($view)
            $previousRight = 0.0
            foreach ($child in $content.Children) {
                $left = $child.TranslatePoint((New-Object Windows.Point(0, 0)), $content).X
                $right = $left + $child.ActualWidth
                if ($left -lt ($previousRight - $Tolerance) -or $right -gt ($content.ActualWidth + $Tolerance)) {
                    throw "Clipped/overlapping row item at width=$width turns=$turnCount left=$left right=$right content=$($content.ActualWidth)."
                }
                $previousRight = $right
            }
            $last = $content.Children[$content.Children.Count - 1]
            $gap = $content.ActualWidth - $previousRight - $last.Margin.Right
            if ([Math]::Abs($gap) -gt $Tolerance) { throw "Unused trailing width=$gap at width=$width turns=$turnCount." }
            $meters = @($content.Children | Where-Object {
                [Windows.Automation.AutomationProperties]::GetName($_) -like 'GitHub credits *' -or
                [Windows.Automation.AutomationProperties]::GetName($_) -like 'Local use *'
            })
            $expectedMeters = 1
            if ($width -ge 560) { $expectedMeters = 2 }
            if ($meters.Count -ne $expectedMeters) { throw "Missing meters at width=$width turns=$turnCount." }
            $strips = @($content.Children | Where-Object { $_ -is [Windows.Controls.StackPanel] })
            if ($width -lt 330 -and $strips.Count) { throw 'Narrow rows must not show turn bars.' }
            if ($strips.Count) {
                $buttons = @($strips[0].Children)
                if ($buttons.Count -lt 4 -or $buttons.Count -gt 20 -or $buttons.Count -gt $turnCount) { throw 'Incorrect visible turn count.' }
                for ($barIndex = 0; $barIndex -lt $buttons.Count; $barIndex++) {
                    $button = $buttons[$barIndex]
                    $slot = $button.ActualWidth + $button.Margin.Left + $button.Margin.Right
                    if ($slot -lt (6 - $Tolerance) -or $slot -gt (16 + $Tolerance)) { throw "Turn slot out of range: $slot." }
                    $turnIndex = $turnCount - $buttons.Count + $barIndex
                    $tooltip = [Windows.Automation.AutomationProperties]::GetName($button)
                    if ($tooltip -notlike "Turn $turnIndex`:*") { throw "Wrong newest-turn ordering: $tooltip." }
                    if ($button.ToolTip.Content -ne $tooltip) { throw 'Turn tooltip lost its exact accessible text.' }
                }
            }
            if ($turnCount -ge 4 -and $width -ge 394 -and -not $strips.Count) { throw 'Roomy rows must show the available turn chart.' }
            $checks++
        }
        $content = $contentField.GetValue($view)
        $first = $content.Children[0]
        $view.Update($snapshot, $true, 'Connected', $null, $false)
        if (-not [object]::ReferenceEquals($first, $content.Children[0])) { throw 'An unchanged update rebuilt the row.' }
        $checks++
        $stateWidth = [Math]::Max(800, ($Widths | Measure-Object -Maximum).Maximum)
        foreach ($state in 'paused', 'stale', 'signed-out', 'unavailable', 'offline', 'mismatch') {
            $snapshot.IsPaused = $state -eq 'paused'
            $snapshot.Account.Status = 'available'
            $snapshot.Account.AsOfUtc = $now
            if ($state -eq 'stale') { $snapshot.Account.AsOfUtc = $now.AddHours(-1) }
            if ($state -eq 'signed-out' -or $state -eq 'unavailable') { $snapshot.Account.Status = $state }
            $isConnected = $state -ne 'offline' -and $state -ne 'mismatch'
            $status = 'Connected'
            if ($state -eq 'offline') { $status = 'Reconnecting' }
            if ($state -eq 'mismatch') { $status = [CopilotUsageMeter.Client.PipeUsageClient]::VersionMismatchStatus }
            $view.Update($snapshot, $isConnected, $status, $null, $false)
            $view.Width = $stateWidth
            $view.Measure((New-Object Windows.Size($stateWidth, 60)))
            $view.Arrange((New-Object Windows.Rect(0, 0, $stateWidth, 60)))
            $view.UpdateLayout()
            $content = $contentField.GetValue($view)
            $previousRight = 0.0
            foreach ($child in $content.Children) {
                $left = $child.TranslatePoint((New-Object Windows.Point(0, 0)), $content).X
                $right = $left + $child.ActualWidth
                if ($left -lt ($previousRight - $Tolerance) -or $right -gt ($content.ActualWidth + $Tolerance)) {
                    throw "Clipped/overlapping $state row item with turns=$turnCount."
                }
                $previousRight = $right
            }
            $menu = $viewType.GetField('menu', $flags).GetValue($view)
            if ($menu.IsEnabled -ne $isConnected) { throw "Incorrect action availability in $state state." }
            if ($state -eq 'signed-out' -and -not @($content.Children | Where-Object {
                $_ -is [Windows.Controls.Button] -and [Windows.Automation.AutomationProperties]::GetName($_) -eq 'Sign in'
            }).Count) { throw 'Signed-out row lost its Sign in action.' }
            if ($state -eq 'mismatch' -and -not @($content.Children | Where-Object {
                $_ -is [Windows.Controls.TextBlock] -and $_.Text -eq 'Update needed'
            }).Count) { throw 'Mismatch row lost its Update needed label.' }
            $checks++
        }
    }
    $progress = $viewType.GetField('rowProgress', $flags).GetValue($view)
    $snapshot.IsPaused = $false
    foreach ($case in @(
        @{ Connected = $true; Local = $true; Account = $false; Manual = $false; Waiting = $false; Expected = $false },
        @{ Connected = $true; Local = $true; Account = $true; Manual = $false; Waiting = $false; Expected = $true },
        @{ Connected = $true; Local = $true; Account = $false; Manual = $false; Waiting = $false; Expected = $false },
        @{ Connected = $true; Local = $true; Account = $false; Manual = $true; Waiting = $false; Expected = $true },
        @{ Connected = $true; Local = $true; Account = $false; Manual = $false; Waiting = $false; Expected = $false },
        @{ Connected = $true; Local = $true; Account = $false; Manual = $false; Waiting = $true; Expected = $true },
        @{ Connected = $false; Local = $true; Account = $true; Manual = $true; Waiting = $true; Expected = $false },
        @{ Connected = $true; Local = $false; Account = $false; Manual = $false; Waiting = $false; Expected = $false }
    )) {
        $snapshot.IsRefreshing = $case.Local -or $case.Account
        $snapshot.IsAccountRefreshing = $case.Account
        $busy = [CopilotUsageMeter.Panel.Core.UsageDisplay]::ShowRefreshProgress($snapshot, $case.Connected, $case.Manual, $case.Waiting)
        $view.Update($snapshot, $case.Connected, 'Connected', $null, $busy)
        $visibility = [Windows.Visibility]::Collapsed
        if ($case.Expected) { $visibility = [Windows.Visibility]::Visible }
        if ($progress.IsIndeterminate -ne $case.Expected -or $progress.Visibility -ne $visibility) {
            throw "Incorrect progress state: connected=$($case.Connected) local=$($case.Local) account=$($case.Account) manual=$($case.Manual) waiting=$($case.Waiting)."
        }
        $checks++
    }
    $snapshot.Local.Status = 'unavailable'
    $view.Update($snapshot, $true, 'Connected', $null, $false)
    $addChart = $viewType.GetMethod('AddChart', $flags)
    if ($null -eq $addChart) { throw 'The compact popup chart renderer is missing.' }
    $chartHost = New-Object Windows.Controls.StackPanel
    $chartArguments = [object[]]@($chartHost.PSObject.BaseObject, 400.0)
    $null = $addChart.Invoke($view, $chartArguments)
    $chatCostLine = @($chartHost.Children | Where-Object {
        $_ -is [Windows.Controls.TextBlock] -and $_.Text.Contains('This chat 16') -and $_.Text.Contains('$0.16 estd.')
    })
    if (-not $chatCostLine.Count) {
        $renderedText = @($chartHost.Children | Where-Object { $_ -is [Windows.Controls.TextBlock] } | ForEach-Object { $_.Text }) -join ' | '
        throw "The popup chart hid an available chat cost when monthly local usage was unavailable. Rendered: $renderedText"
    }
    $checks++
    Write-Output "PASS: $checks real-view checks (legacy/Changes/artifacts placement, collapsed-artifact visibility, growing/shrinking widths, full row use, no clipping/overlap, meter tiers, turn limits/order/tooltips, stable unchanged update, six additional states, quiet local progress, clearing account/manual/chat progress and chat cost with unavailable monthly data)."
}
finally {
    [CompactLayoutAssemblyResolver]::Detach()
}
