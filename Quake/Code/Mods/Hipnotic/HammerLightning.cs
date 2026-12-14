namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class HammerLightning : Component
{
	[Property] public Model Bolt { get; set; }
	internal GameObject Caster { get; set; }
	private readonly Component[] victims = new Component[4];
	private readonly TimeUntil[] nextPulse = new TimeUntil[4];
	private readonly LightningBeam[] beams = new LightningBeam[4];
	private TimeUntil expires;

	protected override void OnStart() => expires = 0.8f;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expires <= 0 || !Caster.IsValid() ) { GameObject.Destroy(); return; }
		for ( int i = 0; i < victims.Length; i++ )
		{
			if ( nextPulse[i] > 0 ) continue;
			nextPulse[i] = 0.1f;
			bool first = !victims[i].IsValid();
			if ( first ) victims[i] = FindVictim();
			if ( victims[i] is not { } victim )
			{
				var yaw = Rotation.FromYaw( WorldRotation.Yaw() );
				Show( i, TraceWorld( WorldPosition + yaw.Forward * 200 + yaw.Right * Game.Random.Float( -200, 200 ) ).EndPosition );
				continue;
			}

			var bounds = victim.GetComponent<Collider>()?.GetWorldBounds();
			var end = bounds is { } box ? box.Mins + box.Size * Game.Random.Float( 0.25f, 0.75f ) : victim.WorldPosition;
			if ( ((IDamageable)victim).Health <= 0 || TraceWorld( end ).Hit ) { victims[i] = null; continue; }
			Show( i, end );
			float damage = first ? 80 : 30;
			if ( Vector3.Dot( (victim.WorldPosition - WorldPosition).Normal, WorldRotation.Forward ) < 0.3f ) damage *= 0.5f;
			LightningBeam.DamageAlong( this, WorldPosition, end, damage, Caster );
			nextPulse[i] = 0.2f;
		}
	}

	private SceneTraceResult TraceWorld( Vector3 end ) => Scene.Trace.Ray( WorldPosition, end )
		.IgnoreGameObjectHierarchy( Caster ).WithoutTags( "trigger", "player", "npc", "playerclip" ).Run();

	private Component FindVictim()
	{
		Component closest = null;
		float distance = 350 * 350;
		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 350 ) ) )
		{
			if ( go.GetComponentInParent<IDamageable>() is not Component actor || actor.GameObject == Caster || ((IDamageable)actor).Health <= 0 ) continue;
			if ( !actor.GetComponent<PlayerController>().IsValid() && !actor.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid() ) continue;
			float squared = actor.WorldPosition.DistanceSquared( WorldPosition );
			if ( squared > distance || System.Array.IndexOf( victims, actor ) >= 0 || TraceWorld( actor.WorldPosition + Vector3.Up * 8 ).Hit ) continue;
			distance = squared;
			closest = actor;
		}
		return closest;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show( int slot, Vector3 end )
	{
		if ( !Application.IsHeadless ) (beams[slot] ??= new()).Show( Scene.SceneWorld, Bolt, WorldPosition, end );
	}

	protected override void OnDestroy()
	{
		foreach ( var beam in beams ) beam?.Clear();
	}
}
