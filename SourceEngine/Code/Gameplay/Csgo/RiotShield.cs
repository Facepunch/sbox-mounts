namespace Source1.Csgo;

public sealed class RiotShield : MeleeWeapon, Component.IDamageable.IEvents
{
	float _durability = 650;

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( e.Cancelled || !Inventory.IsValid() || Inventory.ActiveItem != this || e.Victim != Inventory.GameObject ) return;
		var hit = e.DamageInfo;
		if ( !hit.Tags.Has( DamageTags.Bullet ) || !WorldModel.IsValid() ) return;
		var renderer = WorldModel.GetComponentInChildren<SkinnedModelRenderer>();
		if ( !renderer.IsValid() || !renderer.Model.IsValid() ) return;

		var transform = renderer.WorldTransform;
		if ( !renderer.Model.Trace.Ray( transform.PointToLocal( hit.Origin ), transform.PointToLocal( hit.Position ) ).Run().Hit ) return;
		e.Cancelled = true;
		_durability -= e.AcceptedDamage;
		if ( _durability <= 0 ) Inventory.Remove( this );
	}
}
