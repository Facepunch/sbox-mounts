namespace Quake;

internal static partial class Blast
{
	private static Sprite dot;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayEffects( Vector3 position, string path, float volume, float attenuation, bool particles )
	{
		if ( Application.IsHeadless ) return;
		MapAudio.PlayLocal( path, position, volume, attenuation: attenuation );
		if ( !particles ) return;
		var go = new GameObject( true, "Explosion particles" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var effect = go.AddComponent<ParticleEffect>();
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 40;
		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = dot ??= Sandbox.Sprite.FromTexture( Texture.White );
		for ( int i = 0; i < 1024; i++ )
		{
			var p = effect.Emit( position + Vector3.Random * 16, 0 );
			p.Velocity = Vector3.Random * Game.Random.Float( 0, 256 );
			p.Color = Color.Lerp( Color.Yellow, Color.Red, Game.Random.Float() );
			p.Size = Vector3.One * 1.5f;
			p.DeathTime = p.BornTime + Game.Random.Float( 0.2f, 0.8f );
		}
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.8f;
	}
}
