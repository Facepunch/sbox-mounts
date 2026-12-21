namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class TeslaCoil : Component
{
	[Property] public bool Triggered { get; set; }
	[Property] public bool StartsOn { get; set; }
	[Property] public bool Monsters { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public float SearchTime { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public Model Bolt { get; set; }
	[Property] public string ChargeSound { get; set; }
	[Property] public string FireSound { get; set; }

	private bool searching, charged;
	private TimeUntil next, deadline;
	private GameObject activator;

	protected override void OnStart()
	{
		searching = !Triggered && StartsOn;
		next = Game.Random.Float();
	}

	public void Activate( GameObject caller = null )
	{
		if ( !Networking.IsHost || (Triggered && searching) ) return;
		searching = Triggered || !searching;
		charged = false;
		activator = caller;
		deadline = SearchTime;
		next = 0;
	}

	internal bool Visible( Component target, float radius, out Vector3 end )
	{
		end = target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
		return end.DistanceSquared( WorldPosition ) <= radius * radius && !Scene.Trace.Ray( WorldPosition, end )
			.IgnoreGameObjectHierarchy( target.GameObject ).WithoutTags( "trigger", "npc", "player", "playerclip" ).Run().Hit;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !searching || next > 0 ) return;
		next = 0.25f;
		int count = 0;
		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, Radius ) ) )
		{
			if ( go.GetComponentInParent<IDamageable>() is not Component target || ((IDamageable)target).Health <= 0 ) continue;
			if ( !target.GetComponent<PlayerController>().IsValid() && !(Monsters && target.GameObject.Tags.Has( "npc" )) ) continue;
			if ( target.GetComponent<TeslaArc>().IsValid() || !Visible( target, Radius, out _ ) ) continue;
			if ( !charged && Wait > 0 )
			{
				charged = true;
				next = Wait;
				if ( ChargeSound is not null ) MapAudio.Play( ChargeSound, WorldPosition );
				return;
			}
			var arc = target.GameObject.AddComponent<TeslaArc>();
			arc.Coil = this;
			arc.Victim = target;
			arc.Attacker = activator;
			if ( ++count == Limit ) break;
		}
		if ( count > 0 )
		{
			if ( FireSound is not null ) MapAudio.Play( FireSound, WorldPosition );
			if ( Triggered ) searching = false;
			charged = false;
			next = (Duration > 0 ? Duration : 1) + 0.3f;
		}
		else if ( Triggered && deadline <= 0 ) searching = false;
	}
}

[Hide]
public sealed class TeslaArc : Component
{
	[Property] public TeslaCoil Coil { get; set; }
	internal Component Victim;
	internal GameObject Attacker;
	private readonly LightningBeam beam = new();
	private TimeUntil next, expires;

	protected override void OnStart()
	{
		next = 0;
		expires = Coil.IsValid() && Coil.Duration > 0 ? Coil.Duration : float.PositiveInfinity;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 ) return;
		if ( !Coil.IsValid() || !Victim.IsValid() || ((IDamageable)Victim).Health <= 0 || expires <= 0 || !Coil.Visible( Victim, Coil.Radius + 10, out var end ) )
		{
			Destroy();
			return;
		}
		next = System.MathF.Max( 0, (float)next + 0.1f );
		Show( Coil.WorldPosition, end );
		LightningBeam.DamageAlong( Coil, Coil.WorldPosition, end, Coil.Damage, attacker: Attacker );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show( Vector3 start, Vector3 end )
	{
		if ( !Application.IsHeadless && Coil.IsValid() ) beam.Show( Scene.SceneWorld, Coil.Bolt, start, end );
	}

	protected override void OnDestroy() => beam.Clear();
}
