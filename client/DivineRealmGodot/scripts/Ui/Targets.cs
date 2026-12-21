using DivineRealm.Sim.Definitions;

namespace DivineRealm.Client.Ui;

/// <summary>What a card is placed on.</summary>
public enum PlacementTarget
{
    None,
    Region,      // buildings, plants, creatures
    Settlement,  // livestock, training
    ArmyUnit,    // weapons
}

public static class Targets
{
    /// <summary>The kind of thing a card of this category is placed on (same rule as the CLI).</summary>
    public static PlacementTarget For(ItemCategory category) => category switch
    {
        ItemCategory.Livestock or ItemCategory.Training => PlacementTarget.Settlement,
        ItemCategory.Weapon => PlacementTarget.ArmyUnit,
        _ => PlacementTarget.Region,
    };

    public static string Describe(PlacementTarget target) => target switch
    {
        PlacementTarget.Region => "region",
        PlacementTarget.Settlement => "settlement",
        PlacementTarget.ArmyUnit => "army unit",
        _ => "",
    };
}
