namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Blocker : Component
{
	[Property] public ModelCollider Hull { get; set; }
	[Property] public Collider Contact { get; set; }
	[Property] public string OnSound { get; set; }
	[Property] public string OffSound { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnSolidChanged ) )]
	public bool Solid { get; set; }

	protected override void OnStart()
	{
		Apply( Solid );
		if ( Networking.IsHost && Solid && OnSound is not null ) MapAudio.Play( OnSound, WorldPosition );
	}

	private void OnSolidChanged( bool previous, bool current ) => Apply( current );

	private void Apply( bool solid )
	{
		if ( Hull.IsValid() ) Hull.Enabled = solid;
		if ( Contact.IsValid() ) Contact.Enabled = solid;
	}

	public void Toggle()
	{
		if ( !Networking.IsHost ) return;
		Solid = !Solid;
		if ( (Solid ? OnSound : OffSound) is { } sound ) MapAudio.Play( sound, WorldPosition );
	}
}
