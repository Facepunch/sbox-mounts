namespace Quake;

[Hide]
public sealed class Telefrag : Component, Component.ITriggerListener
{
	private GameObject traveler;
	private bool isPlayer;
	private readonly HashSet<GameObject> touched = [];

	internal static void Place( GameObject traveler, Vector3 feet, BBox hull, bool isPlayer, float duration = 0.2f )
	{
		var bounds = hull.Grow( 1 );
		var field = new GameObject( false, "Teleport arrival" ) { NetworkMode = NetworkMode.Never, WorldPosition = feet };
		var zone = field.AddComponent<Telefrag>();
		zone.traveler = traveler;
		zone.isPlayer = isPlayer;
		var collider = field.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = bounds.Size;
		collider.IsTrigger = collider.Static = true;
		field.AddComponent<TemporaryEffect>().DestroyAfterSeconds = duration;
		field.Enabled = true;
		foreach ( var occupant in field.Scene.FindInPhysics( new BBox( feet + bounds.Mins, feet + bounds.Maxs ) ).ToArray() )
			zone.Touch( occupant );
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.IsValid() ) Touch( other.GameObject );
	}

	private void Touch( GameObject occupant )
	{
		if ( !traveler.IsValid() || !occupant.IsValid() || occupant.GetComponentsInParent<IDamageable>( includeSelf: true ).FirstOrDefault( d => d.MaxHealth > 0 ) is not Component target
			|| target.GameObject == traveler || ((IDamageable)target).Health <= 0 || !touched.Add( target.GameObject ) ) return;
		if ( !isPlayer && target.GetComponent<PlayerController>().IsValid() )
			target = traveler.GetComponents<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 ) as Component;
		if ( target.IsValid() )
			((IDamageable)target).OnDamage( new DamageInfo( 50000, GameObject, GameObject )
				{ Origin = WorldPosition, Position = target.WorldPosition, Tags = ["telefrag"] } );
	}
}
