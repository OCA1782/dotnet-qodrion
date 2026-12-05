using Qodrion.Worker.BuildTest;

namespace Qodrion.Worker.Remediation;

/// <summary>QODR-0175 — dry-run'ın build/test doğrulaması (soyutlama: testlerde sahte, üretimde <see cref="BuildTestRunner"/>).</summary>
public interface IRemediationBuildVerifier
{
    /// <param name="sandboxRoot">Yamalı geçici kopya (tek kullanımlık; yerinde build edilir).</param>
    Task<BuildTestResult> VerifyAsync(string sandboxRoot, CancellationToken cancellationToken);
}

/// <summary>Gerçek `dotnet build/test` (QODR-0173 motoru): <c>BuildTest:Enabled</c> operatör opt-in'i ve SDK gerekir; yoksa "NotRun" döner.</summary>
public class BuildTestRemediationVerifier(IBuildTestRunner runner) : IRemediationBuildVerifier
{
    public Task<BuildTestResult> VerifyAsync(string sandboxRoot, CancellationToken cancellationToken) =>
        runner.RunAsync(sandboxRoot, [], workDirIsDisposable: true, cancellationToken);
}

/// <summary>Build doğrulaması yapmayan (yalnızca söz dizimi) eski davranış.</summary>
public class NoBuildVerifier : IRemediationBuildVerifier
{
    public Task<BuildTestResult> VerifyAsync(string sandboxRoot, CancellationToken cancellationToken) =>
        Task.FromResult(BuildTestResult.NotRun("Build doğrulaması yapılandırılmadı (yalnızca söz dizimi denetimi)."));
}
