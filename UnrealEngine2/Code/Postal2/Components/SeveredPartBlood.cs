using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class SeveredPartBlood : LoosePartBlood, Component.IDamageable
{
	public record struct Settings( float Health, float BlastScale, float SplitMomentum );
	[Property] public Settings Damage { get; set; }
	[Property] public string First { get; set; }
	[Property] public string Second { get; set; }
	TimeUntil nextHit;
	float damageTaken;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 || nextHit > 0 || GameObject.IsDestroyed ) return;
		nextHit = 0.1f;
		var blood = GameObject.GetPrefab( Effect )?.GetComponent<PawnBlood>();
		if ( !blood.IsValid() ) return;
		if ( hit.Tags.HasAny( "scythe", "machete" ) && First is not null && Second is not null )
		{
			var first = Model.Load( First );
			var second = Model.Load( Second );
			if ( first is { IsError: false } && second is { IsError: false } )
			{
				First = Second = null;
				var dir = WorldRotation.Forward;
				var radius = GetComponent<HullCollider>().Radius;
				var other = GameObject.Clone( WorldTransform.WithPosition( WorldPosition - dir * (2 * radius) ) );
				other.GetComponent<ModelRenderer>().Model = first;
				GetComponent<ModelRenderer>().Model = second;
				WorldPosition += dir * (2 * radius);
				var body = GetComponent<Rigidbody>();
				var speed = Damage.SplitMomentum / body.Mass;
				other.GetComponent<Rigidbody>().Velocity = body.Velocity + (Vector3.Up * 0.5f + dir) * speed;
				body.Velocity += (Vector3.Up * 0.5f - dir) * speed;
				other.NetworkSpawn( true, null );
				MountedPawn.PlayBurst( blood.LimbBurst, hit.Position );
				return;
			}
		}
		bool shell = hit.Tags.Has( "buckshot" ) && hit.Attacker.IsValid() && hit.Attacker.WorldPosition.Distance( hit.Position ) < 200 * Units.InchesPerUnit;
		if ( !hit.Tags.HasAny( "bullet", "buckshot", "shock", "anthrax", "fire", "burn" ) )
			damageTaken += hit.Damage * (hit.Tags.Has( "explosion" ) ? Damage.BlastScale : hit.Tags.Has( "slash" ) ? Game.Random.Float( 0.5f, 1 ) : 1);
		if ( shell || (Damage.Health > 0 && damageTaken >= Damage.Health) )
		{
			MountedPawn.PlayBurst( blood.LimbBurst, hit.Position );
			GameObject.Destroy();
			return;
		}
		if ( PawnBlood.MakesBlood( hit ) )
			PawnBlood.Impact( Effect, GameObject, WorldPosition, hit.Position, Vector3.Zero, hit.Impulse ?? hit.Position - hit.Origin, false );
	}
}
