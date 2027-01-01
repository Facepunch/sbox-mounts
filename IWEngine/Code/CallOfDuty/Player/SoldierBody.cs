namespace IWEngine.CallOfDuty;

/// <summary>Shows a player as one of the game's soldiers.</summary>
[Hide]
public sealed class SoldierBody : PlayerBody
{
	internal override IWMount Game => IWMount.Of( GameMount.Id );
	internal override ISoldier Wanted => SoldierSystem.Of( Player );
	private protected override string WristBone => "bip01 r hand";
	private protected override GameObject Seat => Vehicle.SeatOf( Player )?.GameObject;
	private protected override bool IsInside => Vehicle.Hides( Vehicle.SeatOf( Player ) );
	private protected override FigureState State => StateOf( Player, Weapon );

	/// <summary>What a player does right now, on foot or in a vehicle.</summary>
	internal static new FigureState StateOf( PlayerController player, BaseCombatWeapon weapon )
	{
		var state = PlayerBody.StateOf( player, weapon );
		var seat = Vehicle.SeatOf( player );
		if ( seat.IsValid() ) state.InAir = false;
		state.Seat = Vehicle.PoseIn( seat );
		return state;
	}
}
