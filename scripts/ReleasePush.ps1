# 在修改版本文件前先准备好精确的推送参数；仅允许替换 tag，绝不强推分支。
function Get-ReleasePushArguments {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$TagName,
        [switch]$Force
    )

    $tagRef = "refs/tags/$TagName"
    # --refs 仅返回附注 tag 对象本身，不包含其解引用后的提交对象。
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
