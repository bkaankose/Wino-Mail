#requires -Version 7.0
<#
.SYNOPSIS
Submits a built Store package to Microsoft Store through the Partner Center submission API.
.DESCRIPTION
Creates a new submission from the last published one, sets "What's new in this version" in every
listing language, replaces the packages with the given .msixupload, uploads it and commits the
submission, then follows its status until certification starts or the commit fails.

The submission keeps targetPublishMode Manual: after certification the owner presses Publish in
Partner Center. The script refuses to run while another submission is pending and never deletes one.

  -DryRun                 Sign in, read the app and its last submission, check the package and notes,
                          and print what would happen. Changes nothing.
  -Status [-SubmissionId] Print the status of a submission (default: the pending one, otherwise the
                          last published one). -Wait follows it while the commit is in progress.

Credentials come only from WINO_STORE_SUBMISSION_TENANT_ID, WINO_STORE_SUBMISSION_CLIENT_ID and
WINO_STORE_SUBMISSION_CLIENT_SECRET. See docs/releases-windows.md and docs/local-script-environment.md.
#>
[CmdletBinding(DefaultParameterSetName = 'Submit')]
param(
    [Parameter(ParameterSetName = 'Submit')][string]$Version,
    [Parameter(ParameterSetName = 'Submit')][string]$PackagePath,
    [Parameter(ParameterSetName = 'Submit')][string]$NotesPath,
    [Parameter(ParameterSetName = 'Submit')][string]$ReleasesRoot = $env:WINO_RELEASES_ROOT,
    [Parameter(ParameterSetName = 'Submit')][switch]$DryRun,
    [Parameter(ParameterSetName = 'Submit')][switch]$NonInteractive,
    [Parameter(ParameterSetName = 'Status', Mandatory)][switch]$Status,
    [Parameter(ParameterSetName = 'Status')][string]$SubmissionId,
    [Parameter(ParameterSetName = 'Status')][switch]$Wait,
    [string]$AppId = '9NCRCVJC50WL',
    [int]$TimeoutMinutes = 120
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$script:ManifestPath = Join-Path $script:Root 'src/Wino.Mail.WinUI/Package.appxmanifest'
$script:ApiBase = 'https://manage.devcenter.microsoft.com/v1.0/my/'
$script:NotesLimit = 1500
$script:BlockSize = 8MB
$script:Token = $null
$script:TokenExpires = [DateTimeOffset]::MinValue
$script:Credentials = $null

function Get-SubmissionCredentials {
    $values = @{}
    foreach ($name in @('WINO_STORE_SUBMISSION_TENANT_ID', 'WINO_STORE_SUBMISSION_CLIENT_ID', 'WINO_STORE_SUBMISSION_CLIENT_SECRET')) {
        $values[$name] = [Environment]::GetEnvironmentVariable($name)
        if ([string]::IsNullOrWhiteSpace($values[$name])) { throw "Set $name before submitting. See docs/local-script-environment.md." }
    }
    return [pscustomobject]@{
        TenantId = $values.WINO_STORE_SUBMISSION_TENANT_ID.Trim()
        ClientId = $values.WINO_STORE_SUBMISSION_CLIENT_ID.Trim()
        ClientSecret = $values.WINO_STORE_SUBMISSION_CLIENT_SECRET.Trim()
    }
}

function Update-StoreToken {
    param([switch]$Force)

    if (-not $Force -and $script:Token -and [DateTimeOffset]::UtcNow.AddMinutes(5) -lt $script:TokenExpires) { return }
    $body = @{
        grant_type = 'client_credentials'
        client_id = $script:Credentials.ClientId
        client_secret = $script:Credentials.ClientSecret
        scope = 'https://manage.devcenter.microsoft.com/.default'
    }
    try {
        $response = Invoke-RestMethod -Method Post -Uri "https://login.microsoftonline.com/$($script:Credentials.TenantId)/oauth2/v2.0/token" -Body $body
    }
    catch { throw "Partner Center sign-in failed. Check the WINO_STORE_SUBMISSION_ variables. $($_.Exception.Message)" }
    $script:Token = $response.access_token
    $script:TokenExpires = [DateTimeOffset]::UtcNow.AddSeconds([int]$response.expires_in)
}

function Test-TransientFailure {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord)

    $response = $ErrorRecord.Exception.PSObject.Properties['Response']
    if ($null -eq $response -or $null -eq $response.Value) { return $true }
    $code = [int]$response.Value.StatusCode
    return $code -eq 408 -or $code -eq 429 -or $code -ge 500
}

function Get-StatusCode {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord)
    $response = $ErrorRecord.Exception.PSObject.Properties['Response']
    if ($null -eq $response -or $null -eq $response.Value) { return 0 }
    return [int]$response.Value.StatusCode
}

# GET and PUT are retried on transient failures. POST is not: a retried create or commit could act twice.
function Invoke-Store {
    param([string]$Method, [string]$Path, [object]$Body = $null)

    $attempt = 0
    while ($true) {
        $attempt++
        Update-StoreToken
        $request = @{ Method = $Method; Uri = $script:ApiBase + $Path; Headers = @{ Authorization = "Bearer $script:Token" } }
        if ($null -ne $Body) {
            $request.ContentType = 'application/json; charset=utf-8'
            $request.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 30))
        }
        elseif ($Method -ne 'GET') {
            # Partner Center rejects a POST without this header, even when it has no body.
            $request.ContentType = 'application/json'
            $request.Body = ''
        }
        try { return Invoke-RestMethod @request }
        catch {
            $failure = $_
            $code = Get-StatusCode $failure
            if ($code -eq 401 -and $attempt -eq 1) { Update-StoreToken -Force; continue }
            if ($Method -eq 'POST' -or $attempt -ge 6 -or -not (Test-TransientFailure $failure)) {
                $detail = if ($failure.ErrorDetails -and $failure.ErrorDetails.Message) { $failure.ErrorDetails.Message } else { $failure.Exception.Message }
                throw "$Method $Path failed$(if ($code) { " ($code)" }): $detail"
            }
            $delay = [Math]::Min(120, 10 * $attempt)
            Write-Warning "$Method $Path failed$(if ($code) { " ($code)" }); retrying in $delay s."
            Start-Sleep -Seconds $delay
        }
    }
}

function Get-ManifestVersion {
    $manifest = [xml](Get-Content -LiteralPath $script:ManifestPath -Raw)
    return ([version][string]$manifest.Package.Identity.Version).ToString(4)
}

function Get-PackageVersion {
    param([string]$Path)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $bundles = @($zip.Entries | Where-Object { $_.FullName -match '\.(msixbundle|appxbundle|msix|appx)$' })
        if ($bundles.Count -ne 1) { throw "$Path must contain one package; it contains $($bundles.Count)." }
        if ($bundles[0].FullName -notmatch '_(\d+\.\d+\.\d+\.\d+)_') { throw "Cannot read the version from $($bundles[0].FullName) in $Path." }
        return [pscustomobject]@{ Version = [version]$Matches[1]; Entries = @($zip.Entries | ForEach-Object FullName) }
    }
    finally { $zip.Dispose() }
}

function Read-StoreNotes {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Path is missing. Run: pwsh scripts/release/release.ps1 publish <x.y.z> -DryRun"
    }
    $raw = (Get-Content -LiteralPath $Path -Raw -Encoding utf8) -replace "`r`n", "`n"
    $notes = @{}
    if ([IO.Path]::GetExtension($Path) -eq '.json') {
        $json = $raw | ConvertFrom-Json
        foreach ($property in $json.PSObject.Properties) { $notes[$property.Name.ToLowerInvariant()] = ([string]$property.Value).Trim() }
    }
    else { $notes['*'] = $raw.Trim() }
    foreach ($key in $notes.Keys) {
        if (-not $notes[$key]) { throw "$Path has empty notes$(if ($key -ne '*') { " for $key" })." }
        if ($notes[$key].Length -gt $script:NotesLimit) {
            throw "$Path has $($notes[$key].Length) characters$(if ($key -ne '*') { " for $key" }); Partner Center allows $($script:NotesLimit)."
        }
    }
    return $notes
}

# The release notes are written in English only, so every listing gets the English text unless a
# JSON notes file names the language. A JSON file without the language falls back to its en-us entry.
function Get-ListingNotes {
    param([hashtable]$Notes, [string]$Language)
    if ($Notes.ContainsKey('*')) { return $Notes['*'] }
    $key = $Language.ToLowerInvariant()
    if ($Notes.ContainsKey($key)) { return $Notes[$key] }
    if ($Notes.ContainsKey('en-us')) { return $Notes['en-us'] }
    throw "The notes file has no entry for $Language and no en-us entry."
}

function Write-SubmissionStatus {
    param([object]$State)

    Write-Host "Status: $($State.status)"
    $details = $State.PSObject.Properties['statusDetails']
    if ($null -eq $details -or $null -eq $details.Value) { return }
    foreach ($kind in 'errors', 'warnings') {
        $items = $details.Value.PSObject.Properties[$kind]
        if ($null -eq $items) { continue }
        foreach ($item in @($items.Value)) {
            if ($null -eq $item) { continue }
            $line = "  ${kind}: $($item.code) $($item.details)"
            if ($kind -eq 'errors') { Write-Host $line -ForegroundColor Red } else { Write-Host $line -ForegroundColor Yellow }
        }
    }
    $reports = $details.Value.PSObject.Properties['certificationReports']
    if ($null -ne $reports) { foreach ($report in @($reports.Value)) { if ($report) { Write-Host "  report: $($report.date) $($report.reportUrl)" } } }
}

function Wait-Submission {
    param([string]$Id)

    $deadline = [DateTimeOffset]::UtcNow.AddMinutes($TimeoutMinutes)
    while ($true) {
        $state = Invoke-Store GET "applications/$AppId/submissions/$Id/status"
        Write-Host "$(Get-Date -Format HH:mm) $($state.status)"
        if ($state.status -ne 'CommitStarted') { return $state }
        if ([DateTimeOffset]::UtcNow -gt $deadline) { throw "Submission $Id is still CommitStarted after $TimeoutMinutes minutes. Follow it with -Status -SubmissionId $Id -Wait." }
        Start-Sleep -Seconds 30
    }
}

function Send-PackageArchive {
    param([string]$ZipPath, [string]$UploadUrl)

    $http = [Net.Http.HttpClient]::new()
    $http.Timeout = [TimeSpan]::FromMinutes(30)
    $stream = [IO.File]::OpenRead($ZipPath)
    try {
        $uri = [Uri]$UploadUrl
        $ids = [Collections.Generic.List[string]]::new()
        $buffer = [byte[]]::new($script:BlockSize)
        $total = [Math]::Ceiling($stream.Length / $script:BlockSize)
        $index = 0
        while (($read = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $id = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($index.ToString('d6')))
            $ids.Add($id)
            $blockUri = "$($uri.AbsoluteUri)&comp=block&blockid=$([Uri]::EscapeDataString($id))"
            for ($attempt = 1; ; $attempt++) {
                $content = [Net.Http.ByteArrayContent]::new($buffer, 0, $read)
                try {
                    $response = $http.PutAsync($blockUri, $content).GetAwaiter().GetResult()
                    if ($response.IsSuccessStatusCode) { break }
                    $failure = "$([int]$response.StatusCode) $($response.ReasonPhrase)"
                }
                catch { $failure = $_.Exception.Message }
                if ($attempt -ge 5) { throw "Uploading block $index failed: $failure" }
                Write-Warning "Block $index failed ($failure); retrying."
                Start-Sleep -Seconds (5 * $attempt)
            }
            $index++
            if ($index % 10 -eq 0 -or $index -eq $total) { Write-Host "  $index of $total blocks" }
        }
        $blockList = '<?xml version="1.0" encoding="utf-8"?><BlockList>' + (($ids | ForEach-Object { "<Latest>$_</Latest>" }) -join '') + '</BlockList>'
        $response = $http.PutAsync("$($uri.AbsoluteUri)&comp=blocklist", [Net.Http.StringContent]::new($blockList)).GetAwaiter().GetResult()
        if (-not $response.IsSuccessStatusCode) { throw "Committing the uploaded blocks failed: $([int]$response.StatusCode) $($response.ReasonPhrase)" }
    }
    finally {
        $stream.Dispose()
        $http.Dispose()
    }
}

$script:Credentials = Get-SubmissionCredentials
Update-StoreToken
$app = Invoke-Store GET "applications/$AppId"
$pending = $app.PSObject.Properties['pendingApplicationSubmission']
$pendingId = if ($null -ne $pending -and $null -ne $pending.Value) { [string]$pending.Value.id } else { '' }
$published = $app.PSObject.Properties['lastPublishedApplicationSubmission']
$publishedId = if ($null -ne $published -and $null -ne $published.Value) { [string]$published.Value.id } else { '' }
Write-Host "App:        $($app.primaryName) ($AppId)"

if ($Status) {
    $id = if ($SubmissionId) { $SubmissionId } elseif ($pendingId) { $pendingId } else { $publishedId }
    if (-not $id) { throw 'The app has no pending or published submission.' }
    Write-Host "Submission: $id$(if ($id -eq $pendingId) { ' (pending)' } elseif ($id -eq $publishedId) { ' (last published)' })"
    $state = if ($Wait) { Wait-Submission $id } else { Invoke-Store GET "applications/$AppId/submissions/$id/status" }
    Write-SubmissionStatus $state
    return
}

if (-not $Version) { $Version = Get-ManifestVersion }
$Version = ([version]$Version).ToString(4)
$shortVersion = ([version]$Version).ToString(3)
if (-not $PackagePath) {
    if ([string]::IsNullOrWhiteSpace($ReleasesRoot)) { throw 'Set the WINO_RELEASES_ROOT environment variable to the release folder (for example D:\Wino Releases), or pass -ReleasesRoot or -PackagePath.' }
    $PackagePath = Join-Path $ReleasesRoot "$Version/Store/WinoMail_Store_$Version.msixupload"
}
if (-not $NotesPath) { $NotesPath = Join-Path $script:Root "release-notes/.out/$shortVersion/store.txt" }
$PackagePath = [IO.Path]::GetFullPath($PackagePath)
if (-not (Test-Path -LiteralPath $PackagePath -PathType Leaf)) { throw "The Store package is missing: $PackagePath. Build it with build-releases.ps1 -Store." }
if ([IO.Path]::GetExtension($PackagePath) -ne '.msixupload') { throw "$PackagePath is not an .msixupload file." }
$package = Get-PackageVersion $PackagePath
if ($package.Version -ne [version]$Version) { throw "$PackagePath contains version $($package.Version), not $Version." }
$notes = Read-StoreNotes $NotesPath
$packageName = [IO.Path]::GetFileName($PackagePath)

if (-not $publishedId) { throw 'The app has no published submission to start from. Create the first submission in Partner Center.' }
$base = Invoke-Store GET "applications/$AppId/submissions/$publishedId"
foreach ($existing in @($base.applicationPackages)) {
    $existingVersion = $existing.PSObject.Properties['version']
    if ($null -ne $existingVersion -and $existingVersion.Value -and [version]$existingVersion.Value -ge $package.Version) {
        $message = "The published submission already has $($existing.fileName) ($($existingVersion.Value)). The new package must have a higher version."
        if ($DryRun) { Write-Warning $message } else { throw $message }
    }
}
$languages = @($base.listings.PSObject.Properties.Name)

Write-Host "Package:    $PackagePath ($([Math]::Round((Get-Item -LiteralPath $PackagePath).Length / 1MB, 1)) MB, $($package.Version))"
Write-Host "Notes:      $NotesPath"
Write-Host "Published:  submission $publishedId, publish mode $($base.targetPublishMode)"
Write-Host "Packages to remove:"
@($base.applicationPackages) | ForEach-Object { Write-Host "  $($_.fileName) ($($_.version))" }
Write-Host "Release notes for $($languages.Count) listings:"
foreach ($language in $languages) { Write-Host "  $language`: $((Get-ListingNotes $notes $language).Length) characters" }
if ($pendingId) {
    $message = "Submission $pendingId is pending in Partner Center. Finish or delete it there first; this script does not touch it."
    if ($DryRun) { Write-Warning $message } else { throw $message }
}

if ($DryRun) {
    Write-Host "Dry run: a real run creates a submission from $publishedId, sets the notes, replaces the packages with $packageName, uploads it, commits with publish mode Manual and follows certification. Nothing was changed." -ForegroundColor Yellow
    return
}
if (-not $NonInteractive) {
    $answer = Read-Host "Create and commit a Store submission for $Version? (yes/no)"
    if ($answer -notin 'yes', 'y') { Write-Host 'Cancelled.'; return }
}

$submission = Invoke-Store POST "applications/$AppId/submissions"
$id = [string]$submission.id
$uploadUrl = [string]$submission.fileUploadUrl
Write-Host "Created submission $id"

foreach ($listing in $submission.listings.PSObject.Properties) {
    $listing.Value.baseListing | Add-Member -NotePropertyName releaseNotes -NotePropertyValue (Get-ListingNotes $notes $listing.Name) -Force
}
foreach ($existing in @($submission.applicationPackages)) { $existing.fileStatus = 'PendingDelete' }
$submission.applicationPackages = @($submission.applicationPackages) + [pscustomobject]@{
    fileName = $packageName; fileStatus = 'PendingUpload'; minimumDirectXVersion = 'None'; minimumSystemRam = 'None'
}
$submission.targetPublishMode = 'Manual'
foreach ($name in 'fileUploadUrl', 'statusDetails') { $submission.PSObject.Properties.Remove($name) }
$updated = Invoke-Store PUT "applications/$AppId/submissions/$id" $submission
Write-Host "Updated: $((@($updated.applicationPackages) | ForEach-Object { "$($_.fileName)=$($_.fileStatus)" }) -join ', ')"

$workFolder = Join-Path ([IO.Path]::GetTempPath()) "wino-store-$id"
$null = New-Item -ItemType Directory -Force -Path $workFolder
$zipPath = Join-Path $workFolder 'upload.zip'
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try { $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $PackagePath, $packageName, [IO.Compression.CompressionLevel]::NoCompression) }
    finally { $archive.Dispose() }
    Write-Host "Uploading $([Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)) MB"
    Send-PackageArchive $zipPath $uploadUrl
    Write-Host 'Uploaded'
}
finally { Remove-Item -LiteralPath $workFolder -Recurse -Force -ErrorAction SilentlyContinue }

try { $null = Invoke-Store POST "applications/$AppId/submissions/$id/commit" }
catch {
    $commitError = $_.Exception.Message
    # A failed response can still start the commit; only a submission still waiting for it failed.
    $state = Invoke-Store GET "applications/$AppId/submissions/$id/status"
    if ($state.status -eq 'PendingCommit') { throw "Committing submission $id failed: $commitError" }
    Write-Warning "The commit request failed, but the submission is $($state.status). Continuing."
}
Write-Host "Committed submission $id"
$state = Wait-Submission $id
Write-SubmissionStatus $state
if ($state.status -match 'Failed$') { throw "Submission $id ended as $($state.status)." }
Write-Host "Submission $id is in $($state.status). Press Publish in Partner Center after certification." -ForegroundColor Green
