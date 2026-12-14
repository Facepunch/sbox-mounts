namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class Explosion : Component
{
	[Property] public float Delay { get; set; }
	[Property] public bool Once { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public bool Particles { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public string[] Sprites { get; set; }
	[Property] public int Style { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public int Size { get; set; }
	[Property] public bool Dust { get; set; }
	[Property] public string DustModel { get; set; }
	[Property] public Vector3 Speed { get; set; }
	[Property] public Vector3 Variation { get; set; }
	[Property] public int Count { get; set; }
	private int activation;

	public void Activate()
	{
		if ( !Networking.IsHost || (Once && activation != 0) ) return;
		_ = Fire( ++activation );
	}

	private async Task Fire( int version )
	{
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !IsValid || version != activation ) return;
		if ( Dust )
		{
			ShowDust();
			return;
		}

		if ( Damage > 0 ) Blast.Damage( this, GameObject, WorldPosition, Damage );
		int size = Size == -1 ? (int)System.MathF.Floor( 1 + Game.Random.Float() * 2.5f ) : Size;
		if ( Sprites is not null && size > 0 && size <= Sprites.Length && Sprites[size - 1] is { } sprite )
			Blast.Show( sprite, WorldPosition, Style == 3 || (Style == 0 && size == 1) ? 10 : 20 );
		if ( Colors is { Length: > 0 } ) PaletteBurst.Show( WorldPosition, Colors );
		Blast.PlayEffects( WorldPosition, Sound, 1, 1, Particles );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowDust()
	{
		if ( Application.IsHeadless || DustModel is null || Model.Load( DustModel ) is not { IsError: false } model ) return;
		var dust = new GameObject( true, "Door dust" ) { NetworkMode = NetworkMode.Never, WorldPosition = WorldPosition };
		var effect = dust.AddComponent<ParticleEffect>();
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 800;
		effect.Collision = true;
		dust.AddComponent<ParticleModelRenderer>().Choices = [model];
		int total = 1 + (int)System.MathF.Floor( 0.5f + Game.Random.Float() * Count );
		for ( int i = 0; i < total; i++ )
		{
			var particle = effect.Emit( WorldPosition + WorldRotation.Right * (Game.Random.Float( -1, 1 ) * Speed.y), 0 );
			particle.Size = Vector3.One;
			particle.Velocity = WorldRotation.Forward * (Speed.x + Game.Random.Float() * Variation.x)
				+ WorldRotation.Right * (Game.Random.Float( -1, 1 ) * (Speed.y + Game.Random.Float() * Variation.y))
				+ WorldRotation.Up * (Speed.z + Game.Random.Float() * Variation.z);
			particle.DeathTime = particle.BornTime + Game.Random.Float( 1, 4 );
		}
		dust.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 4;
	}
}
