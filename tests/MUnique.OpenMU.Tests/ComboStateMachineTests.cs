// <copyright file="ComboStateMachineTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.Persistence.InMemory;

/// <summary>
/// Tests the Blade Knight's combo as the original counts it (CComboSkill::CheckCombo): a weapon skill
/// always starts a new combo, then two different finishing skills, each within 3 s of the last step.
/// </summary>
[TestFixture]
public class ComboStateMachineTests
{
    private Skill _cyclone = null!;
    private Skill _slash = null!;
    private Skill _deathStab = null!;
    private Skill _twistingSlash = null!;
    private SkillComboDefinition _definition = null!;

    /// <summary>
    /// Builds the combo: Cyclone or Slash, then two of Death Stab and Twisting Slash.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._cyclone = new Skill { Number = 22 };
        this._slash = new Skill { Number = 23 };
        this._deathStab = new Skill { Number = 43 };
        this._twistingSlash = new Skill { Number = 41 };
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        this._definition = context.CreateNew<SkillComboDefinition>();
        this._definition.MaximumCompletionTime = TimeSpan.FromSeconds(3);
        void Step(Skill skill, int order, bool final = false)
        {
            var step = context.CreateNew<SkillComboStep>();
            step.Skill = skill;
            step.Order = order;
            step.IsFinalStep = final;
            this._definition.Steps.Add(step);
        }

        Step(this._cyclone, 1);
        Step(this._slash, 1);
        Step(this._deathStab, 2);
        Step(this._twistingSlash, 2);
        Step(this._deathStab, 3, true);
        Step(this._twistingSlash, 3, true);
    }

    /// <summary>
    /// The plain combo.
    /// </summary>
    [Test]
    public async Task OneTwoThreeAsync()
    {
        Assert.That(await this.RunAsync(this._cyclone, this._deathStab, this._twistingSlash).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Cyclone held (it went twice, or three times) before Death Stab: still a combo. OpenMU's machine
    /// reset on the second Cyclone without starting again, so only an odd count of them worked.
    /// </summary>
    /// <param name="cyclones">How many times Cyclone went.</param>
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public async Task RepeatedOpenerAsync(int cyclones)
    {
        var skills = Enumerable.Repeat(this._cyclone, cyclones).Append(this._deathStab).Append(this._twistingSlash).ToArray();
        Assert.That(await this.RunAsync(skills).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Another weapon skill after the first starts the combo again with it.
    /// </summary>
    [Test]
    public async Task OtherOpenerStartsAgainAsync()
    {
        Assert.That(await this.RunAsync(this._cyclone, this._slash, this._deathStab, this._twistingSlash).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Combos one after the other, with the last skill held a little between them.
    /// </summary>
    [Test]
    public async Task CombosInARowAsync()
    {
        var machine = ComboStateMachine.Create(this._definition);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await machine.RegisterSkillAsync(this._cyclone).ConfigureAwait(false), Is.False);
            Assert.That(await machine.RegisterSkillAsync(this._deathStab).ConfigureAwait(false), Is.False);
            Assert.That(await machine.RegisterSkillAsync(this._twistingSlash).ConfigureAwait(false), Is.True, $"combo {i + 1}");
            Assert.That(await machine.RegisterSkillAsync(this._twistingSlash).ConfigureAwait(false), Is.False);
        }
    }

    /// <summary>
    /// The same finishing skill twice is no combo, as in the original.
    /// </summary>
    [Test]
    public async Task SameFinisherTwiceAsync()
    {
        Assert.That(await this.RunAsync(this._cyclone, this._deathStab, this._deathStab).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// A finishing skill without a weapon skill before is no combo.
    /// </summary>
    [Test]
    public async Task WithoutOpenerAsync()
    {
        Assert.That(await this.RunAsync(this._twistingSlash, this._deathStab, this._twistingSlash).ConfigureAwait(false), Is.False);
    }

    private async Task<bool> RunAsync(params Skill[] skills)
    {
        var machine = ComboStateMachine.Create(this._definition);
        var completed = false;
        foreach (var skill in skills)
        {
            completed = await machine.RegisterSkillAsync(skill).ConfigureAwait(false);
        }

        return completed;
    }
}
