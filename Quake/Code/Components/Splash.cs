namespace Quake;

[Library]
internal static class Splash
{
	private static Sprite dot;

	internal static ParticleEffect Create( string name, Vector3 center, float lifetime )
	{
		var go = new GameObject( true, name ) { WorldPosition = center, NetworkMode = NetworkMode.Never };
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = lifetime;
		return AddParticles( go );
	}

	internal static ParticleEffect AddParticles( GameObject go )
	{
		var effect = go.AddComponent<ParticleEffect>();
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 40;
		var sprite = go.AddComponent<ParticleSpriteRenderer>();
		sprite.Sprite = dot ??= Sprite.FromTexture( Texture.White );
		sprite.Opaque = true;
		return effect;
	}

	internal static Color32[] LavaColors( byte[] palette ) => palette is { Length: >= 696 }
		? Enumerable.Range( 224, 8 ).Select( i => new Color32( palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2] ) ).ToArray()
		: [];

	internal static void EmitImpact( ParticleEffect effect, Vector3 position, Vector3 velocity, byte[] palette, int color, int count )
	{
		if ( palette is not { Length: >= 768 } ) return;
		for ( int i = 0; i < count; i++ )
		{
			var jitter = new Vector3( Game.Random.Int( -8, 7 ), Game.Random.Int( -8, 7 ), Game.Random.Int( -8, 7 ) );
			if ( effect.Emit( position + jitter, 0 ) is not { } particle ) break;
			int p = ((color & ~7) + Game.Random.Int( 0, 7 )) * 3;
			particle.Color = new Color32( palette[p], palette[p + 1], palette[p + 2] );
			particle.Velocity = velocity;
			particle.Size = Vector3.One * 1.5f;
			particle.DeathTime = particle.BornTime + Game.Random.Int( 0, 4 ) * 0.1f;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void SpikeImpact( Vector3 position, Vector3 velocity, string modelPath, int color, int count )
	{
		if ( Application.IsHeadless || Sandbox.Mounting.Directory.Get( "quake" )?.GetByPath( modelPath ) is not AliasModel model ) return;
		var effect = Create( "Spike impact", position, 0.5f );
		EmitImpact( effect, position, velocity, model.Palette, color, count );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Lava( Vector3 center, Color32[] colors )
	{
		if ( Application.IsHeadless || colors is not { Length: 8 } ) return;
		var effect = Create( "Lava splash", center, 2.64f );
		for ( int x = -128; x < 128; x += 8 )
		for ( int y = -128; y < 128; y += 8 )
		{
			var direction = new Vector3( x + Game.Random.Int( 0, 7 ), y + Game.Random.Int( 0, 7 ), 256 );
			var particle = effect.Emit( center + direction.WithZ( Game.Random.Int( 0, 63 ) ), 0 );
			particle.Velocity = direction.Normal * Game.Random.Int( 50, 113 );
			particle.Color = Game.Random.FromArray( colors );
			particle.Size = Vector3.One * 1.5f;
			particle.DeathTime = particle.BornTime + 2 + Game.Random.Int( 0, 31 ) * 0.02f;
		}
	}

	internal static void Teleport( Vector3 center, Color32[] colors )
	{
		var effect = Create( "Teleport splash", center, 0.4f );
		for ( int x = -16; x < 16; x += 4 )
		for ( int y = -16; y < 16; y += 4 )
		for ( int z = -24; z < 32; z += 4 )
		{
			var jitter = new Vector3( Game.Random.Int( 0, 3 ), Game.Random.Int( 0, 3 ), Game.Random.Int( 0, 3 ) );
			var particle = effect.Emit( center + new Vector3( x, y, z ) + jitter, 0 );
			particle.Velocity = new Vector3( y, x, z ).Normal * Game.Random.Int( 50, 113 );
			particle.Color = Game.Random.FromArray( colors );
			particle.Size = Vector3.One * 1.5f;
			particle.DeathTime = particle.BornTime + 0.2f + Game.Random.Int( 0, 7 ) * 0.02f;
		}
	}
}
