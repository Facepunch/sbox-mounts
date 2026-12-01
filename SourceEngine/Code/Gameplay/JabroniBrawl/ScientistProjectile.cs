namespace Source1.JabroniBrawl;

public class ScientistProjectile : Projectile
{
	internal const string FlightModel = "models/jb/proj_sci.mdl";
	const string TrailMaterial = "sprites/trail_white_sprite";
	const string BodyModel = "models/jb/scientist.mdl";
	const string SoundPrefix = "JB.Projectile.Scientist.";
	const float BounceInterval = 0.25f;
	const int BouncesBeforeSettling = 2;

	static readonly Color BounceTrailColor = new Color32( 32, 32, 255, 255 );
	static readonly Color StickyTrailColor = new Color32( 96, 255, 0, 255 );

	static readonly string[] GibModels =
	[
		"models/gibs/gib_scientist_tie.mdl",
		"models/gibs/gib_scientist_glasses_l.mdl",
		"models/gibs/gib_scientist_glasses_r.mdl",
		"models/gibs/gib_scientist_shoe_l.mdl",
		"models/gibs/gib_scientist_shoe_r.mdl"
	];

	[Sync( SyncFlags.FromHost )] public bool HasSettled { get; private set; }
	public int CountedBounces { get; private set; }
	TimeUntil _nextBounce;
	TimeUntil _detonateAt;
	GameObject _body;
	AnimationPlayer _flightAnimation;
	GameObject _stuckSurface;
	Transform _stuckPose;
	Model _tintedModel;
	TrailRenderer _trail;

	static readonly Dictionary<(Material Original, Color Tint), Material> TintedMaterials = new();
	Color ProjectileTint => Sticky ? StickyTrailColor : BounceTrailColor;

	protected virtual bool Sticky => false;
	protected override float Lifetime => 45;
	protected override float Gravity => 800;
	protected override Rotation NextRotation() => WorldRotation;
	protected internal override BlastMode Blast => BlastMode.Traced;
	protected override GameObject FlightIgnoreRoot => CountedBounces > 0 ? null : base.FlightIgnoreRoot;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 12 );

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost ) ProjectileSound( WorldPosition, "Spawn" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() || !Renderer.Enabled ) return;
		if ( Renderer.Model != _tintedModel )
		{
			ApplyTint( Renderer, ProjectileTint );
			_tintedModel = Renderer.Model;
		}
		if ( HasSettled && !Sticky )
		{
			Visual.Enabled = false;
			return;
		}
		if ( HasSettled && _trail.IsValid() ) _trail.Emitting = false;
		var clip = Sticky ? "idle" : "spin";
		_flightAnimation ??= new();
		if ( _flightAnimation.Ensure( Renderer, [(clip, true)], clip ) )
			_flightAnimation.Tick();
	}

	protected override void AttachTrail( Vector3 tail )
	{
		if ( MountedEffects.BeamTexture( TrailMaterial, MountName ) is not { } texture ) return;

		var tint = ProjectileTint;
		var trail = Visual.AddComponent<TrailRenderer>();
		trail.Texturing = texture;
		trail.Face = SceneLineObject.FaceMode.Camera;
		trail.Opaque = false;
		trail.Color = Gradient.FromColors( tint, tint.WithAlpha( 0 ) );
		trail.Width = new Curve( new Curve.Frame( 0, 48 ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, 32 ) );
		trail.LifeTime = 0.5f;
		_trail = trail;
	}

	protected override bool Simulate()
	{
		if ( !HasSettled ) return true;
		if ( _stuckSurface.IsValid() )
			WorldTransform = _stuckSurface.WorldTransform.ToWorld( _stuckPose );
		else if ( _body.IsValid() )
			WorldPosition = _body.WorldPosition;
		if ( _detonateAt <= 0 ) Detonate();
		return false;
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}

		var target = contact.GameObject;
		var actor = target?.GetComponentInParent<PlayerController>().IsValid() == true
			|| target?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true;
		if ( actor ) PlayImpact( contact, SoundPrefix + "HitPlayer", impactEffect: false );
		if ( _nextBounce <= 0 )
		{
			CountedBounces++;
			_nextBounce = BounceInterval;
		}
		if ( !Sticky && !actor && CountedBounces < BouncesBeforeSettling )
		{
			Reflect( contact, 1 );
			PlayImpact( contact, SoundPrefix + "Bounce", impactEffect: false );
			return;
		}
		Settle( contact );
	}

	void Settle( SceneTraceResult contact )
	{
		HasSettled = true;
		var speech = ScientistSpeech.Choose( Sticky );
		if ( Sticky )
		{
			_stuckSurface = contact.GameObject;
			if ( _stuckSurface.IsValid() ) _stuckPose = _stuckSurface.WorldTransform.ToLocal( WorldTransform );
		}
		else
		{
			_body = CreateBody( contact );
		}
		Velocity = Vector3.Zero;
		_detonateAt = speech.Duration;
		PlaySpeech( _body.IsValid() ? _body : GameObject, speech.Sample, Game.Random.Int( 95, 105 ) / 100f );
	}

	GameObject CreateBody( SceneTraceResult contact )
	{
		var model = Model.Load( $"mount://{Mount.GameId}/{BodyModel}.vmdl" );
		if ( !model.IsValid() || model.IsError || model.Physics?.Parts is not { Count: > 0 } ) return null;
		var facing = contact.Normal.WithZ( 0 );
		var rotation = facing.LengthSquared > 0.001f ? Rotation.LookAt( facing ) : Rotation.FromYaw( WorldRotation.Yaw() );
		var position = contact.EndPosition + contact.Normal * 8 - Vector3.Up * (1 - contact.Normal.z) * 32;

		var body = new GameObject( false, "Scientist projectile ragdoll" ) { WorldPosition = position, WorldRotation = rotation };
		body.Tags.Add( "projectile" );
		var renderer = body.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.Model = model;
		var physics = body.AddComponent<ModelPhysics>();
		physics.Model = model;
		physics.Renderer = renderer;
		body.Enabled = true;
		if ( !Application.IsDedicatedServer ) ApplyTint( renderer, ProjectileTint );
		body.NetworkSpawn();
		return body;
	}

	static void ApplyTint( SkinnedModelRenderer renderer, Color tint )
	{
		if ( Sandbox.Mounting.Directory.Get( Mount.GameId ) is not Mount mount ) return;
		const string prefix = "source1/jbep3/";
		var materials = renderer.Materials;
		for ( var i = 0; i < materials.Count; i++ )
		{
			var original = materials.GetOriginal( i );
			if ( !original.IsValid() || !original.Name.StartsWith( prefix, System.StringComparison.Ordinal ) ) continue;
			if ( !TintedMaterials.TryGetValue( (original, tint), out var material ) || !material.IsValid() )
			{
				var path = Path.ChangeExtension( original.Name[prefix.Length..], ".vmt" );
				if ( mount.GetByPath( $"mount://{Mount.GameId}/{path}.vmat" ) is null ) continue;
				var source = mount.GetSourceMaterial( path ).Source;
				var parameters = new VmtParameters( VmtFile.SelectParameters( source ), path );
				if ( !parameters.Boolean( "$blendtintbybasealpha" ) ) continue;
				material = original.CreateCopy();
				material.Set( "g_vSourceColorTint", ((Color32)tint).ToColor( srgb: true ) );
				TintedMaterials[(original, tint)] = material;
			}
			materials.SetOverride( i, material );
		}
	}

	protected override void Expire() => Detonate();

	void Detonate()
	{
		ScatterGibs( WorldPosition );
		Explode( particle: "jb_explosion_base", sound: SoundPrefix + "Explode" );
	}

	protected override void OnDestroy()
	{
		_flightAnimation?.Dispose();
		if ( Networking.IsHost && _body.IsValid() ) _body.Destroy();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ProjectileSound( Vector3 position, string role )
	{
		if ( Sounds.Sound( SoundPrefix + role, Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlaySpeech( GameObject speaker, string sample, float pitch )
	{
		if ( Application.IsDedicatedServer || !speaker.IsValid()
			|| Sandbox.Mounting.Directory.Get( Mount.GameId ) is not SourceGameMount mount ) return;
		var wave = mount.LoadContentSound( $"sound/scientist/{sample}.wav" );
		if ( wave is null ) return;
		var handle = Sound.PlayFile( wave, 0.85f, pitch );
		if ( !handle.IsValid() ) return;
		handle.Parent = speaker;
		handle.FollowParent = true;
		handle.LocalTransform = global::Transform.Zero;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ScatterGibs( Vector3 position )
	{
		if ( Application.IsDedicatedServer ) return;
		foreach ( var model in GibModels )
		{
			var direction = Game.Random.VectorInCube( 1 ).WithZ( Game.Random.Float( 0.2f, 1 ) ).Normal;
			WeaponEffects.SpawnShell( model, position, Rotation.LookAt( direction ), direction * Game.Random.Float( 170, 320 ),
				new Angles( 200, 300, 200 ), Mount.GameId, lifetime: 5, bounce: null, casing: false );
		}
	}
}

public sealed class StickyScientistProjectile : ScientistProjectile
{
	protected override bool Sticky => true;
}
