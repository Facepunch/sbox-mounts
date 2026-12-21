namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class RelayChoice : Component
{
	[Property] public bool Random { get; set; }
	[Property] public float FirstChance { get; set; }
	[Property] public bool StartWithSecond { get; set; }
	[Property] public Doo First { get; set; }
	[Property] public Doo Second { get; set; }
	private bool toggled;

	public void ResetCycle() { if ( Networking.IsHost ) toggled = StartWithSecond; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		bool second = Random ? Game.Random.Float( 0, 1 ) >= FirstChance : StartWithSecond ^ toggled;
		if ( !Random ) toggled = !toggled;
		this.RunDoo( second ? Second : First, c => c.SetArgument( "user", user ) );
	}
}
