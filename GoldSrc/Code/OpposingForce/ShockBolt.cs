using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class ShockBolt : NpcProjectile
{
	private const string FlightModel = "mount://opfor/gearbox/models/shock_effect.mdl.vmdl";
	private static readonly Color BoltColor = new Color32( 0, 220, 255 );

	internal override float LaunchSpeed => 2000;
	internal override float Lifetime => 5;
	internal override string HitTag => "shock";

	internal static void Launch( GameObject shooter, Vector3 position, Vector3 aim ) =>
		Fire<ShockBolt>( shooter, FlightModel, 10, null, position, aim, null );

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "hl1" ) is not GameMount stock ) return;
		if ( stock.GetIndexedSprite( "flare3" ) is { } flare )
		{
			var glow = GameObject.AddComponent<SpriteRenderer>();
			glow.Sprite = flare;
			glow.Size = 12;
			glow.Color = BoltColor;
			glow.Additive = true;
		}
		ProjectileTrail.Attach( GameObject, stock, "Shock bolt trail", "lgtning", 0.12f, 1.5f, BoltColor );
	}

	internal override void Guide()
	{
		if ( !WaterBody.Find( Scene, WorldPosition ).IsValid() ) return;
		Blast.DamageInRadius( GameObject, Shooter, WorldPosition, 100, 150, "shock", "blast" );
		Impact( WorldPosition );
		GameObject.Destroy();
	}

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		if ( victim is Component target )
			DamageVictim( victim, position, amount: WeaponDamage.ForTarget( Shooter, target.GameObject, Damage, 15 ) );
		Impact( position );
	}

	private void Impact( Vector3 position )
	{
		ModelMount?.NpcAudio.Emit( "weapons/shock_impact.wav", position );
		ShowImpact( position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void ShowImpact( Vector3 position )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "opfor" ) is not GameMount mount ) return;
		Blast.SpriteEffect( mount, "Shock impact", "muzzle_shock", position, 0.25f, 20 );
	}
}
