Describe 'Export-SectigoCertificate destination' -Tag 'Cmdlet' {
    It 'Refuses a path outside the file system instead of writing a file with that name' {
        $null = Connect-Sectigo -BaseUrl 'https://sectigo.example/api' -Username 'user' -Password 'pass' -CustomerUri 'example'
        { Export-SectigoCertificate -CertificateId 1 -Path 'Variable:certificate.der' -Format Der } |
            Should -Throw -ErrorId 'InvalidPath*'
    }
}
