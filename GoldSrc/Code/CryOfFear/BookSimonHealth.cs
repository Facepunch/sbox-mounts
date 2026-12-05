namespace GoldSrc.CryOfFear;

/// <summary>
/// The ending's invisible map actor pools damage from the separate Book Simon encounters.
/// </summary>
[Hide]
public sealed class BookSimonHealth : Component
{
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Property] public float MaximumHealth { get; set; }

	internal static BookSimonHealth FindFor( HalfLife.Npc source, string name )
	{
		var map = source.GetComponent<Maps.Monster>()?.Map;
		return map.IsValid() ? map.Find( name )?.GetComponent<BookSimonHealth>() : null;
	}

	internal static void ScaleBulletHit( IDamageable.DamageEvent hit )
	{
		var tags = hit.DamageInfo.Tags;
		if ( tags.Has( "bullet" ) && !tags.Has( "club" ) && !tags.Has( "blast" ) && !tags.Has( "slash" ) )
			hit.AcceptedDamage *= 0.3f;
	}

	internal void ApplyDamage( float damage, bool sourceKilled, GameObject attacker )
	{
		if ( !Networking.IsHost || Health <= 0 || damage <= 0 ) return;

		Health = sourceKilled ? 0 : System.MathF.Max( 0, Health - damage );
		var actor = GetComponent<Maps.Monster>();
		if ( Health <= 0 ) actor?.FireDeathTarget( attacker );
		else actor?.FireDamageTarget();
	}
}
