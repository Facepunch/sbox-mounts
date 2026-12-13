namespace Quake;

[Hide]
public sealed class SpikeTrap : Component
{
	[Property] public Model Projectile { get; set; }
	public enum ProjectileKind { Spike, SuperSpike, Laser }
	[Property] public ProjectileKind Kind { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public string ImpactSound { get; set; }
	[Property] public string[] Ricochets { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float AutomaticSpeed { get; set; } = 500;
	[Property] public float InitialDelay { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost && Interval > 0 ) _ = Repeat();
	}

	private async Task Repeat()
	{
		await GameTask.DelaySeconds( InitialDelay );
		while ( IsValid && Networking.IsHost )
		{
			Fire( AutomaticSpeed );
			await GameTask.DelaySeconds( Interval );
		}
	}

	public void Activate() => Fire( Kind == ProjectileKind.Laser ? 600f : 500f );

	private void Fire( float speed )
	{
		if ( !Networking.IsHost ) return;
		if ( FireSound is not null ) MapAudio.Play( FireSound, WorldPosition );
		int damage = Kind switch { ProjectileKind.Laser => 15, ProjectileKind.SuperSpike => 18, _ => 9 };
		var impact = Kind switch
		{
			ProjectileKind.Laser => Nail.ImpactKind.Laser, ProjectileKind.SuperSpike => Nail.ImpactKind.SuperSpike,
			_ => Nail.ImpactKind.Spike
		};
		Nail.Launch( GameObject, GameObject, Projectile, WorldTransform, damage, speed, Kind == ProjectileKind.Laser ? 5f : 6f,
			Kind == ProjectileKind.Laser ? ImpactSound : Nail.Ricochet( Ricochets ), impact: impact );
	}
}
