namespace GoldSrc.HalfLife;

[Hide]
public sealed class CorpseDamage : Component, Component.IDamageable
{
	[Property] public float Health { get; set; }
	[Property] public bool Human { get; set; }
	[Property] public Npc.BloodColor Blood { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	internal interface IGibEffect
	{
		void ScatterGibs( BBox hull, Vector3 eye, Vector3 direction, Npc.BloodColor blood );
	}

	internal int HeadGibVariant { get; set; } = -1;
	internal bool HasHeadGib { get; set; } = true;

	internal static void Attach( GameObject go, SkinnedModelRenderer renderer, float health, GibSet set, Npc.BloodColor blood )
	{
		var damage = go.AddComponent<CorpseDamage>();
		damage.Renderer = renderer;
		damage.Health = health;
		damage.Human = set == GibSet.Human;
		damage.Blood = blood;
	}

	internal static void AddTriggerHull( GameObject go )
	{
		// Include the low corpse hull in area damage queries while the hitboxes follow its pose.
		var hull = go.AddComponent<BoxCollider>();
		hull.IsTrigger = true;
		hull.Center = Vector3.Up * 4;
		hull.Scale = new Vector3( 32, 32, 8 );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || !(hit.Damage > 0) ) return;
		var amount = Npc.HitGroups( hit ).Has( "hitgroup_1" ) ? hit.Damage * 3 : hit.Damage;
		BloodEffects.Wound( GameObject, Blood, hit, amount );
		var tags = hit.Tags;
		if ( !(tags.Has( "crush" ) || tags.Has( "fall" ) || tags.Has( "blast" ) || tags.Has( "explosion" ) || tags.Has( "sonic" ) || tags.Has( "club" )) ) return;
		if ( amount < Health )
		{
			Health -= amount * 0.1f;
			return;
		}

		Health = 0;
		var hull = new BBox( WorldPosition - new Vector3( 16, 16, 0 ), WorldPosition + new Vector3( 16, 16, 8 ) );
		var head = Renderer.GetAttachment( "eyes" )?.Position ?? hull.Center;
		var direction = Npc.DamageDirection( hit, hit.Attacker, hull.Center );
		if ( GetComponent<IGibEffect>() is { } effect )
			effect.ScatterGibs( hull, head, direction, Blood );
		else
			Gib.Scatter( hull, head, direction, -50, Human, Blood,
				skull: HasHeadGib, sourceModel: Renderer.Model?.ResourcePath, headVariant: HeadGibVariant );
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount ) mount.NpcAudio.Emit( "common/bodysplat.wav", WorldPosition );
		GetComponent<DeadGrunt>()?.TossWeapon();
		GameObject.Destroy();
	}
}
