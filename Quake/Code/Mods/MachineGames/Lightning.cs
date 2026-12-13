namespace Quake.Mods.MachineGames;

[Hide]
public sealed class Lightning : Component
{
	[Property] public LightningEndpoint[] Endpoints { get; set; } = [];
	[Property] public Model Bolt { get; set; }
	[Property] public string SoundPath { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public bool PickOne { get; set; }
	[Property] public bool Reverse { get; set; }

	public void Fire()
	{
		if ( !Networking.IsHost || Endpoints.Length == 0 ) return;
		LightningEndpoint chosen = null;
		int count = 0;
		foreach ( var endpoint in Endpoints )
		{
			if ( !endpoint.IsValid() ) continue;
			if ( !PickOne ) Strike( endpoint );
			else if ( Game.Random.Next( ++count ) == 0 ) chosen = endpoint;
		}
		if ( chosen.IsValid() ) Strike( chosen );
	}

	private void Strike( LightningEndpoint endpoint )
	{
		var start = Reverse ? endpoint.WorldPosition : WorldPosition;
		var end = Reverse ? WorldPosition : endpoint.WorldPosition;
		end = Scene.Trace.Ray( start, end ).WithoutTags( "trigger", "player", "npc", "playerclip" ).Run().EndPosition;
		endpoint.Flash( this, start, end );
		if ( Damage > 0 ) LightningBeam.DamageAlong( this, start, end, Damage );
		endpoint.Trigger();
	}
}

[Hide]
public sealed class LightningEndpoint : Component
{
	[Property] public Doo OnStrike { get; set; }
	[Property] public Doo OnSecondStrike { get; set; }
	private readonly LightningBeam beam = new();

	internal void Trigger()
	{
		this.RunDoo( OnStrike );
		this.RunDoo( OnSecondStrike );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Flash( Lightning source, Vector3 start, Vector3 end )
	{
		if ( Application.IsHeadless || !source.IsValid() ) return;
		MapAudio.PlayLocal( source.SoundPath, WorldPosition, source.Volume );
		beam.Show( Scene.SceneWorld, source.Bolt, start, end );
	}

	protected override void OnDisabled() => beam.Clear();
}
