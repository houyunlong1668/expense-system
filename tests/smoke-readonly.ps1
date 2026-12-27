param(
    [string]$BaseUrl = 'http://localhost:5083',
    [string]$Password = $env:EXPENSE_DEMO_PASSWORD
)

# 只读冒烟检查：不创建、不修改、不删除任何业务数据，可用于上线前/答辩环境自检。
if (-not $Password) { $Password = '123456' }
$BaseUrl = $BaseUrl.TrimEnd('/')

$script:passed = 0
$script:failed = 0
$script:skipped = 0

function Invoke-Api {
    param(
        [string]$Method,
        [string]$Path,
        [string]$Token,
        [object]$Body = $null
    )
    $headers = @{}
    if ($Token) { $headers['Authorization'] = "Bearer $Token" }
    $params = @{
        Uri = "$BaseUrl$Path"
        Method = $Method
        Headers = $headers
        ErrorAction = 'Stop'
    }
    if ($null -ne $Body) {
        $params['ContentType'] = 'application/json; charset=utf-8'
        $params['Body'] = [System.Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 8))
    }
    try {
        $resp = Invoke-WebRequest @params
        $json = $null
        try { $json = $resp.Content | ConvertFrom-Json } catch { }
        return [pscustomobject]@{ Status = [int]$resp.StatusCode; Data = $json }
    } catch {
        $response = $_.Exception.Response
        $status = if ($response) { [int]$response.StatusCode } else { 0 }
        $json = $null
        $errorText = $_.ErrorDetails.Message
        if (-not [string]::IsNullOrWhiteSpace($errorText)) {
            try { $json = $errorText | ConvertFrom-Json } catch { }
        }
        return [pscustomobject]@{ Status = $status; Data = $json }
    }
}

function Assert-Status {
    param([string]$Name, [int]$Actual, [int]$Expected)
    if ($Actual -eq $Expected) {
        $script:passed++
        Write-Host ("  [PASS] {0} -> {1}" -f $Name, $Actual)
    } else {
        $script:failed++
        Write-Host ("  [FAIL] {0} -> {1} (expected {2})" -f $Name, $Actual, $Expected)
    }
}

function Skip-Check {
    param([string]$Name, [string]$Reason)
    $script:skipped++
    Write-Host ("  [SKIP] {0}: {1}" -f $Name, $Reason)
}

Write-Host "== 1. 登录与基础鉴权 =="
$accounts = @{
    employee   = 'Employee'
    manager    = 'DeptManager'
    manager2   = 'DeptManager'
    finance    = 'Finance'
    leader     = 'Leader'
    admin      = 'Admin'
    market_mgr = 'DeptManager'
    market_emp = 'Employee'
}
$tokens = @{}
$me = @{}
foreach ($username in $accounts.Keys | Sort-Object) {
    $res = Invoke-Api 'POST' '/api/auth/login' $null @{ username = $username; password = $Password }
    Assert-Status "login $username" $res.Status 200
    if ($res.Status -eq 200) {
        $tokens[$username] = $res.Data.data.token
        $me[$username] = $res.Data.data.user
        if ($res.Data.data.user.role -ne $accounts[$username]) {
            $script:failed++
            Write-Host ("  [FAIL] role check {0}: got {1}" -f $username, $res.Data.data.user.role)
        } else {
            $script:passed++
        }
    }
}

$bad = Invoke-Api 'POST' '/api/auth/login' $null @{ username = 'employee'; password = 'wrong-password-for-smoke-test' }
Assert-Status 'login wrong password' $bad.Status 401
$ghost = Invoke-Api 'POST' '/api/auth/login' $null @{ username = 'no_such_user_for_smoke'; password = $Password }
Assert-Status 'login unknown user' $ghost.Status 401
if ($bad.Status -eq 401 -and $ghost.Status -eq 401 -and $bad.Data.message -ne $ghost.Data.message) {
    $script:failed++
    Write-Host "  [FAIL] login failure messages differ (account enumeration risk)"
} elseif ($bad.Status -eq 401 -and $ghost.Status -eq 401) {
    $script:passed++
}

Assert-Status 'claims/my without token' (Invoke-Api 'GET' '/api/claims/my' $null).Status 401

if ($tokens.Count -lt 8) {
    Write-Host "部分演示账号登录失败，后续依赖 Token 的检查将跳过。"
} else {
    Write-Host "== 2. 角色权限边界 =="
    Assert-Status 'employee -> stats' (Invoke-Api 'GET' '/api/stats/overview?months=6' $tokens['employee']).Status 403
    Assert-Status 'employee -> audits' (Invoke-Api 'GET' '/api/audits/claims' $tokens['employee']).Status 403
    Assert-Status 'employee -> admin users' (Invoke-Api 'GET' '/api/admin/users' $tokens['employee']).Status 403
    Assert-Status 'employee -> budgets' (Invoke-Api 'GET' '/api/budgets' $tokens['employee']).Status 403
    Assert-Status 'finance -> stats' (Invoke-Api 'GET' '/api/stats/overview?months=6' $tokens['finance']).Status 200
    Assert-Status 'finance -> audits' (Invoke-Api 'GET' '/api/audits/claims' $tokens['finance']).Status 200
    Assert-Status 'finance -> payments' (Invoke-Api 'GET' '/api/finance/payments' $tokens['finance']).Status 200
    Assert-Status 'finance -> admin users (forbidden)' (Invoke-Api 'GET' '/api/admin/users' $tokens['finance']).Status 403
    Assert-Status 'admin -> admin users' (Invoke-Api 'GET' '/api/admin/users' $tokens['admin']).Status 200
    Assert-Status 'admin -> admin rules' (Invoke-Api 'GET' '/api/admin/rules' $tokens['admin']).Status 200
    Assert-Status 'admin -> audits' (Invoke-Api 'GET' '/api/audits/claims' $tokens['admin']).Status 200
    Assert-Status 'leader -> approval todo' (Invoke-Api 'GET' '/api/approvals/todo' $tokens['leader']).Status 200
    Assert-Status 'employee -> approval todo' (Invoke-Api 'GET' '/api/approvals/todo' $tokens['employee']).Status 200

    Write-Host "== 3. 单据数据隔离（基于现有数据，自动跳过空数据场景） =="
    $empList = Invoke-Api 'GET' '/api/claims/my' $tokens['employee']
    Assert-Status 'employee -> claims/my' $empList.Status 200
    $empClaims = @($empList.Data.data)
    if ($empClaims.Count -eq 0) {
        Skip-Check 'own claim detail' 'employee has no claim'
        Skip-Check 'cross-department claim detail' 'employee has no claim'
    } else {
        $ownId = $empClaims[0].id
        Assert-Status "employee -> own claim $ownId" (Invoke-Api 'GET' "/api/claims/$ownId" $tokens['employee']).Status 200

        if ($me['employee'].departmentId -ne $me['market_mgr'].departmentId) {
            Assert-Status "market_mgr (other dept) -> claim $ownId" (Invoke-Api 'GET' "/api/claims/$ownId" $tokens['market_mgr']).Status 403
        } else {
            Skip-Check 'cross-department claim detail' 'employee and market_mgr are in the same department'
        }

        $mgrList = Invoke-Api 'GET' '/api/claims/my' $tokens['manager']
        $otherClaim = @($mgrList.Data.data) | Where-Object { $_.id -ne $ownId } | Select-Object -First 1
        if ($otherClaim) {
            Assert-Status "employee -> other's claim $($otherClaim.id)" (Invoke-Api 'GET' "/api/claims/$($otherClaim.id)" $tokens['employee']).Status 403
        } else {
            Skip-Check "employee -> other's claim" 'manager has no different claim'
        }
    }
}

Write-Host ""
Write-Host ("只读冒烟检查完成：通过 {0}，失败 {1}，跳过 {2}" -f $script:passed, $script:failed, $script:skipped)
if ($script:failed -gt 0) { exit 1 }
exit 0
