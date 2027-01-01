namespace IWEngine.ModernWarfare2;

/// <summary>Shows a player as one of the game's soldiers.</summary>
[Hide]
public sealed class SoldierBody : PlayerBody
{
	internal override IWMount Game => IWMount.Of( GameMount.Id );
	internal override ISoldier Wanted => SoldierSystem.Of( Player );

	private protected override FigureState State => StateOf( Player, WeaponOf( Player ) );

	/// <summary>What a player does right now.</summary>
	internal static new FigureState StateOf( PlayerController player, BaseCombatWeapon weapon ) => PlayerBody.StateOf( player, weapon ) with { Sprints = player.Velocity.WithZ( 0 ).Length > SoldierMove.SprintsFrom, IsDown = Match.IsDown( player ) };
}
