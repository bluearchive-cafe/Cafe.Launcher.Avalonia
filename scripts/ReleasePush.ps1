# Prepare the exact push before touching version files. Only the tag may be replaced.
function Get-ReleasePushArguments {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$TagName,
        [switch]$Force
    )

    $tagRef = "refs/tags/$TagName"
    # --refs returns the annotated tag object itself, without its peeled commit.
    $remoteTag = git -C $Repository ls-remote --refs --tags origin $tagRef
    if ($LASTEXITCODE -ne 0) {
        throw "Could not query remote tag $TagName on origin"
    }

    $arguments = @("-C", $Repository, "push", "--atomic")
    if ($remoteTag) {
        if (-not $Force) {
            throw "Remote tag $TagName already exists on origin. Use -Force to overwrite, or choose a different version."
        }
        $expected = ($remoteTag -split '\s+')[0]
        Write-Warning "Replacing remote tag $TagName only if it still points to $expected"
        $arguments += "--force-with-lease=$($tagRef):$expected"
    }

    $arguments + @("origin", "HEAD", $tagRef)
}
