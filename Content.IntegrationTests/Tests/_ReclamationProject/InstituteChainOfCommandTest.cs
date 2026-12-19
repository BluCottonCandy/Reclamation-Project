using Content.Server._ReclamationProject.Institute.Uplink;
using Robust.Shared.Prototypes;
using Content.Shared.Roles;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Institute chain of command from the faction doc (user, 2026-12-19):
/// Director > Secretary > Adjudicator > the Division Heads (4 slots) > the divisions. Heads can task the Elite Courser too.
/// </summary>
[TestFixture]
public sealed class InstituteChainOfCommandTest
{
    private static bool Can(string viewer, string target) => InstituteUplinkSystem.CanOrder(viewer, target);

    [Test]
    public void OrdersFollowTheDoc()
    {
        // The Director orders everyone; nobody orders the Director.
        Assert.That(Can("InstituteDirector", "InstituteX9"));
        Assert.That(Can("InstituteDirector", "InstituteRoboticsIntern"));
        Assert.That(Can("InstituteSecretary", "InstituteDirector"), Is.False);

        // The Secretary orders the elites and the Heads, but science goes through the Heads.
        Assert.That(Can("InstituteSecretary", "InstituteX9"));
        Assert.That(Can("InstituteSecretary", "InstituteDivisionHead"));
        Assert.That(Can("InstituteSecretary", "InstituteRoboticsScientist"), Is.False);

        // The Adjudicator outranks the Heads and the Elite Courser, but not the Secretary.
        Assert.That(Can("InstituteAdjudicator", "InstituteDivisionHead"));
        Assert.That(Can("InstituteAdjudicator", "InstituteX9"));
        Assert.That(Can("InstituteAdjudicator", "InstituteSecretary"), Is.False);

        // Division Heads (one 4-slot job) task every division, Security, Gen 3 Synths and the Elite Courser,
        // but not each other or anyone above them.
        Assert.That(Can("InstituteDivisionHead", "InstituteX9"));
        Assert.That(Can("InstituteDivisionHead", "InstituteRoboticsSeniorScientist"));
        Assert.That(Can("InstituteDivisionHead", "InstituteBiosciencesIntern"));
        Assert.That(Can("InstituteDivisionHead", "InstituteCourser"));
        Assert.That(Can("InstituteDivisionHead", "InstituteSecurity"));
        Assert.That(Can("InstituteDivisionHead", "InstituteDivisionHead"), Is.False);
        Assert.That(Can("InstituteDivisionHead", "InstituteAdjudicator"), Is.False);

        // Senior Scientists pass orders down inside their own division only.
        Assert.That(Can("InstituteBiosciencesSeniorScientist", "InstituteBiosciencesScientist"));
        Assert.That(Can("InstituteBiosciencesSeniorScientist", "InstituteBiosciencesIntern"));
        Assert.That(Can("InstituteBiosciencesSeniorScientist", "InstituteBiosciencesSeniorScientist"), Is.False);
        Assert.That(Can("InstituteBiosciencesSeniorScientist", "InstituteRoboticsIntern"), Is.False);

        // SRB: Handler > Lead Courser > Courser.
        Assert.That(Can("InstituteSRBHandler", "InstituteLeadCourser"));
        Assert.That(Can("InstituteLeadCourser", "InstituteCourser"));
        Assert.That(Can("InstituteCourser", "InstituteLeadCourser"), Is.False);

        // Elite Coursers take orders but never give them.
        Assert.That(InstituteUplinkSystem.GivesOrders("InstituteX9"), Is.False);
        Assert.That(Can("InstituteX9", "InstituteCourser"), Is.False);
    }

    [Test]
    public async Task EveryChainJobExists()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var job in InstituteUplinkSystem.JobDivisions.Keys)
                Assert.That(prototypes.HasIndex<JobPrototype>(job), job);
            foreach (var job in InstituteUplinkSystem.EliteJobs)
                Assert.That(prototypes.HasIndex<JobPrototype>(job), job);
        });
        await pair.CleanReturnAsync();
    }
}
