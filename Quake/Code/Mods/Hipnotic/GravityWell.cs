namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class GravityWell : Component
{
	[Property] public BoxCollider Core { get; set; }
	[Property] public float Strength { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public bool PullMonsters { get; set; }
	[Property] public bool Underwater { get; set; }
	private TimeUntil nextPull, nextDamage;

	protected override void OnStart() => nextPull = 0.1f;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( nextDamage <= 0 && Core.IsValid() )
		{
			foreach ( var go in Core.Touching )
			{
				if ( !go.IsValid() || go.GetComponentInParent<IDamageable>() is not { Health: > 0 } target ) continue;
				nextDamage = 0.2f;
				target.OnDamage( new DamageInfo( Damage, GameObject, GameObject ) { Origin = WorldPosition, Position = go.WorldPosition } );
				break;
			}
		}
		if ( nextPull > 0 ) return;
		nextPull = 0.1f;
		int count = 0;
		foreach ( var body in Scene.FindInPhysics( new Sphere( WorldPosition, Radius ) )
			.Select( go => go.GetComponentInParent<Rigidbody>() ).OfType<Rigidbody>().Distinct() )
		{
			if ( !body.GetComponent<PlayerController>().IsValid() && !(PullMonsters && body.GameObject.Tags.Has( "npc" )) ) continue;
			if ( body.GetComponent<IDamageable>() is not { Health: > 0 } ) continue;
			var center = body.GetComponent<Collider>()?.GetWorldBounds().Center ?? body.WorldPosition;
			if ( center.DistanceSquared( WorldPosition ) > Radius * Radius || Scene.Trace.Ray( WorldPosition, center )
				.IgnoreGameObjectHierarchy( body.GameObject ).WithoutTags( "trigger", "npc", "player", "playerclip" ).Run().Hit ) continue;
			float impulse = Underwater && body.GetComponent<Wetsuit>() is { Effective: true } ? Strength * 0.6f : Strength;
			PushVolume.SetVelocity( body, (WorldPosition - body.WorldPosition).Normal * impulse, additive: true );
			if ( ++count == Limit ) break;
		}
	}
}
