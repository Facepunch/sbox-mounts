namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class ParticleField : Component
{
	[Property] public Vector3 Size { get; set; }
	[Property] public int Count { get; set; }
	[Property] public int? RequiredCount { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public string Sound { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		if ( RequiredCount is { } count && (user.IsValid() ? user.GetComponent<Counter>()?.Value ?? 0 : 0) != count ) return;
		Emit();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Emit()
	{
		if ( Application.IsHeadless ) return;
		MapAudio.PlayLocal( Sound, WorldPosition, 1 );
		if ( Colors is not { Length: 8 } || Count <= 0 ) return;
		var extent = Size * 0.5f;
		var start = Vector3.One * 8 - extent;
		var end = extent + Vector3.One * 7.9f;
		if ( Size.z <= Size.x && Size.z <= Size.y ) start.z = end.z = 7.95f;
		else if ( Size.x < Size.z && Size.x <= Size.y ) start.x = end.x = 7.95f;
		else start.y = end.y = 7.95f;
		var effect = Splash.Create( "Particle field", WorldPosition, 0.5f );
		for ( float x = start.x; x <= end.x; x += 16 )
		for ( float y = start.y; y <= end.y; y += 16 )
		for ( float z = start.z; z <= end.z; z += 16 )
		for ( int i = 0; i < Count; i++ )
		{
			var jitter = new Vector3( Game.Random.Int( -8, 7 ), Game.Random.Int( -8, 7 ), Game.Random.Int( -8, 7 ) );
			var particle = effect.Emit( WorldPosition + new Vector3( x, y, z ) + jitter, 0 );
			particle.Color = Game.Random.FromArray( Colors );
			particle.Size = Vector3.One * 1.5f;
			particle.DeathTime = particle.BornTime + Game.Random.Int( 0, 4 ) * 0.1f;
		}
	}
}
