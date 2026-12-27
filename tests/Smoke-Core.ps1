param([string]$BaseUrl = 'http://localhost:18080')
$ErrorActionPreference = 'Stop'

# Creates a customer and vehicle: run against the disposable smoke stack.
$email = 'smoke-' + [Guid]::NewGuid().ToString('N') + '@example.test'
$password = [Guid]::NewGuid().ToString('N') + '!Aa'
$health = Invoke-RestMethod "$BaseUrl/api/health"
if ($health.status -ne 'healthy') { throw 'Liveness check failed.' }
$registration = Invoke-RestMethod "$BaseUrl/api/auth/register" -Method Post -ContentType 'application/json' -Body (@{
    email = $email; password = $password; fullName = 'Smoke Customer'
} | ConvertTo-Json)
if ($registration.data.role -ne 'CUSTOMER') { throw 'Registration did not create CUSTOMER.' }
$login = Invoke-RestMethod "$BaseUrl/api/auth/login" -Method Post -ContentType 'application/json' -Body (@{
    email = $email; password = $password
} | ConvertTo-Json)
$headers = @{ Authorization = 'Bearer ' + $login.data.accessToken }
$db = Invoke-RestMethod "$BaseUrl/api/health/db" -Headers $headers
if ($db.database -ne 'connected') { throw 'Database connection failed.' }
$vehicle = Invoke-RestMethod "$BaseUrl/api/vehicles" -Method Post -Headers $headers -ContentType 'application/json' -Body (@{
    licensePlate = 'SM-' + [Guid]::NewGuid().ToString('N').Substring(0, 10); modelName = 'Smoke'; batteryCapacityCount = 2
} | ConvertTo-Json)
$list = Invoke-RestMethod "$BaseUrl/api/vehicles" -Headers $headers
if ($list.data.totalCount -ne 1 -or $list.data.items[0].vehicleId -ne $vehicle.data.vehicleId) { throw 'Vehicle ownership/query failed.' }
[PSCustomObject]@{ Liveness = 'PASS'; Registration = 'PASS'; Login = 'PASS'; Database = 'PASS'; CreateAndQueryVehicle = 'PASS' }
