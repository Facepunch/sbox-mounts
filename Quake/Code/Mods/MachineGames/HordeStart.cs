namespace Quake.Mods.MachineGames;

[Hide]
public sealed class HordeStart : Component
{
	public enum Kind { Ground, Ranged, Flying, Boss }
	[Property] public Kind Group { get; set; }
	[Property] public bool Closed { get; set; }
	[Property] public bool AllowOccupied { get; set; }
	[Property] public Doo OnSpawn { get; set; }
	private TimeUntil ready;

	public void Toggle() => Closed = !Closed;

	internal bool Available( List<PlayerController> players )
	{
		if ( Closed || ready > 0 ) return false;
		if ( AllowOccupied ) return true;
		float width = Group is Kind.Ranged or Kind.Boss ? 44 : 80;
		var bounds = new BBox( WorldPosition - new Vector3( width, width, 0 ), WorldPosition + new Vector3( width, width, 128 ) );
		foreach ( var player in players )
		{
			var radius = player.BodyRadius;
			var hull = new BBox( player.WorldPosition - new Vector3( radius, radius, 0 ),
				player.WorldPosition + new Vector3( radius, radius, player.CurrentHeight ) );
			if ( bounds.Overlaps( hull ) ) return false;
		}
		return true;
	}

	internal void Use()
	{
		ready = 5;
		RunDoo( OnSpawn, c => c.SetArgument( "user", GameObject ) );
	}
}
