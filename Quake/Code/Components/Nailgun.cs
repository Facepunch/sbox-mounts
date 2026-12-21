namespace Quake;

public sealed class Nailgun : Weapon
{
	[Property] public bool Super { get; set; }
	[Property] public bool Lava { get; set; }
	[Property] public Model Spike { get; set; }
	[Property] public Model SuperSpike { get; set; }
	[Property] public SoundEvent SingleShot { get; set; }
	[Property] public SoundEvent DoubleShot { get; set; }
	[Property] public string[] Ricochets { get; set; }
	private float side = 4;
	private TimeUntil nextShot;

	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Launch( AimRay.Forward );

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void Launch( Vector3 direction )
	{
		if ( !IsActive || !Attacker.IsValid() || nextShot > 0 || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		bool heavy = Super && Ammo1 >= 2;
		var model = heavy ? SuperSpike : Spike;
		if ( model is not { IsError: false } || !TakePrimaryAmmo( heavy ? 2 : 1 ) ) return;
		// Each new burst starts at the right barrel.
		if ( nextShot <= -PrimaryDelay ) side = 4;
		nextShot = PrimaryDelay;
		var rotation = Rotation.LookAt( direction );
		var position = Holder is PlayerController player ? player.WorldPosition + Vector3.Up * 40 : AimRay.Position + Vector3.Down * 6;
		if ( !heavy ) position += rotation.Right * side;
		side = -side;
		Nail.Launch( Attacker, GameObject, model, new Transform( position, rotation ), heavy ? 18 : 9,
			impactSound: Nail.Ricochet( Ricochets ), lava: Lava, immuneTag: Lava ? "quake_lava_man" : null,
			impact: heavy ? Nail.ImpactKind.SuperSpike : Nail.ImpactKind.Spike );
		ReportShot( 2, heavy ? DoubleShot : SingleShot );
	}
}
