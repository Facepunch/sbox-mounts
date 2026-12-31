namespace IWEngine.CallOfDuty2;

/// <summary>Shows a player as one of the game's soldiers.</summary>
[Hide]
public sealed class SoldierBody : PlayerBody
{
	internal override IWMount Game => IWMount.Of( GameMount.Id );
	internal override ISoldier Wanted => SoldierSystem.Of( Player );
}
