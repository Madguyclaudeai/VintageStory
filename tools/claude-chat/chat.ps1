<#
.SYNOPSIS
  Claude's end of the in-game chat (Debug Export 0.6.0 or newer). See LISTEN.md.
.EXAMPLE
  chat.ps1 wait                      # blocks until the player has sent a message, then prints it
  chat.ps1 reply 20261230-1 "text"   # shows text in the game chat and marks the message answered
  chat.ps1 reply 20261230-1 "text" -More   # shows text, the message stays open (progress note)
  chat.ps1 stop                      # tells the game that nobody is listening any more
#>
param(
  [Parameter(Position = 0)][ValidateSet('wait', 'reply', 'stop')][string]$Do = 'wait',
  [Parameter(Position = 1)][string]$Id,
  [Parameter(Position = 2)][string]$Text,
  [string]$File,
  [switch]$More,
  [double]$Minutes = 110,
  [string]$Folder
)
$ErrorActionPreference = 'Stop'
# Not a parameter default: Windows PowerShell 5.1 can leave $PSScriptRoot empty there.
if (-not $Folder) { $Folder = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'Debug exports\claude' }
$utf8 = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = $utf8
$messages = Join-Path $Folder 'messages'
$replies = Join-Path $Folder 'replies'
[void][IO.Directory]::CreateDirectory($messages)
[void][IO.Directory]::CreateDirectory($replies)

function Set-State([string]$state) {
  try { [IO.File]::WriteAllText((Join-Path $Folder 'listener.json'), "{""state"":""$state""}", $utf8) } catch { }
}

switch ($Do) {
  'stop' {
    $f = Join-Path $Folder 'listener.json'
    if (Test-Path -LiteralPath $f) { [IO.File]::Delete($f) }
    'No longer listening.'
  }

  'reply' {
    if ($Id -notmatch '^[0-9A-Za-z-]+$') { throw 'Give the message id first.' }
    $dir = Join-Path $messages $Id
    if (-not (Test-Path -LiteralPath $dir)) { throw "There is no message $Id." }
    if ($File) { $Text = [IO.File]::ReadAllText($File) }
    if ([string]::IsNullOrWhiteSpace($Text)) { throw 'The reply is empty.' }
    # Written under another name first, so the game never reads half a reply.
    $name = '{0}_{1:yyyyMMddHHmmssfff}' -f $Id, (Get-Date)
    $tmp = Join-Path $replies "$name.tmp"
    [IO.File]::WriteAllText($tmp, $Text, $utf8)
    [IO.File]::Move($tmp, (Join-Path $replies "$name.txt"))
    if (-not $More) { [IO.File]::WriteAllText((Join-Path $dir 'answered.txt'), $Text, $utf8) }
    Set-State 'working'
    'Sent to the game chat.'
  }

  'wait' {
    $until = (Get-Date).AddMinutes($Minutes)
    $beat = [DateTime]::MinValue
    while ((Get-Date) -lt $until) {
      $next = Get-ChildItem -LiteralPath $messages -Directory | Sort-Object Name |
        Where-Object { -not (Test-Path -LiteralPath (Join-Path $_.FullName 'answered.txt')) } | Select-Object -First 1
      if ($next) {
        Set-State 'working'
        "MESSAGE $($next.Name)"
        "Folder: $($next.FullName)"
        "Files: $((Get-ChildItem -LiteralPath $next.FullName -File | ForEach-Object Name) -join ', ')"
        [IO.File]::ReadAllText((Join-Path $next.FullName 'message.json'))
        exit 0
      }
      if (((Get-Date) - $beat).TotalSeconds -ge 5) { Set-State 'listening'; $beat = Get-Date }
      Start-Sleep -Milliseconds 500
    }
    'NO MESSAGE yet. Run wait again to keep listening.'
  }
}
