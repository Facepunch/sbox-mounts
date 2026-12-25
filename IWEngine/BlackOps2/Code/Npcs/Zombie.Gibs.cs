namespace BlackOps2;

// Heads and limbs come off by the game's own rules
public sealed partial class Zombie
{
	/// <summary>The pistol that everyone starts with is too weak to tear anything off.</summary>
	const string WeakGun = "m1911_zm";
	/// <summary>Heads come off once this share of health is left, and hits have to take this share to tear off a limb.</summary>
	const float HeadHealth = 0.1f, LimbDamage = 0.1f;
	/// <summary>How near an explosion has to be to the head.</summary>
	const float HeadBlast = 55;
	/// <summary>Without a head it lasts about five seconds.</summary>
	const float BleedShare = 0.2f;
	internal const string BleedTag = "bo2_bleed";
	/// <summary>How wide the blood around a wound is.</summary>
	const float NeckStain = 16, StumpStain = 11;
	/// <summary>Limbs leave a trail for as long as they move.</summary>
	const float DripTime = 0.5f, Resting = 25;
	const float LimbTime = 14, SpurtDelay = 0.3f, CrawlHeight = 22;
	/// <summary>Limbs that fly off at the same time, for everyone together.</summary>
	const int MostLimbs = 3;
	const float LimbWindow = 0.5f;
	const string HeadBurst = "impacts/fx_flesh_hit", HeadSplat = "misc/fx_zombie_bloodsplat", NeckSpurt = "misc/fx_zombie_bloodspurt",
		LimbBurst = "weapon/bullet/fx_flesh_gib_fatal_01", LimbTrail = "trail/fx_trail_blood_streak";

	/// <summary>How it moves and attacks once it has no legs to stand on.</summary>
	[Property] public List<ZombieClip> Crawls { get; set; } = [];
	[Property] public List<ZombieClip> CrawlAttacks { get; set; } = [];
	[Property] public List<ZombieClip> CrawlDeaths { get; set; } = [];
	/// <summary>The effect in its eyes.</summary>
	[Property] public string Eyes { get; set; }

	Gibs Lost { get => (Gibs)SentLost; set => SentLost = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentLost { get; set; }

	GibSet _gibs;
	Gibs _torn, _worn;
	float _healthBefore, _bleedDamage;
	GameObject _bleedAttacker;
	TimeUntil _nextBleed;
	SkinnedModelRenderer _corpse;
	LiveEffect _eyes;
	static RealTimeSince _sinceLimbs = 100;
	static int _limbs;

	/// <summary>The body that everyone sees: its own, or the one it left behind.</summary>
	internal SkinnedModelRenderer Figure => _corpse.IsValid() ? _corpse : Renderer;

	async Task LoadGibs( string body )
	{
		if ( !IsOrdinary || Host is not { } mount ) return;
		try
		{
			_gibs = await mount.GetGibs( body );
		}
		catch ( Exception e )
		{
			// It can do without
			mount.LogWarning( $"Couldn't load what {body} falls apart into: {e.Message}" );
		}
		foreach ( var effect in new[] { HeadBurst, HeadSplat, NeckSpurt, LimbBurst, LimbTrail, Eyes, DirtBurst } ) mount.Pictures?.Prepare( effect );
		_ = mount.Pictures?.Blood;
	}

	/// <summary>Read everything that a kind of zombie needs before the first one shows up.</summary>
	internal static async Task Prepare( string kind )
	{
		if ( Host is not { } mount || GameObject.GetPrefab( PrefabOf( kind ) )?.GetComponent<Zombie>( true ) is not { } zombie ) return;
		foreach ( var body in zombie.Bodies.ToArray() )
		{
			await ModelLoader.LoadPreparedAsync( body );
			await mount.GetGibs( body );
		}
		foreach ( var head in zombie.Heads.ToArray() ) await ModelLoader.LoadPreparedAsync( head );
		await ClipGraph.LoadPreparedAsync( zombie.AnimationGraph );
	}

	internal static string PrefabOf( string kind ) => $"mount://{GameMount.Id}/entities/npcs/{kind}.prefab";

	static GameMount Host => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>See what a hit tears off, on the host.</summary>
	void TearOff( DamageInfo hit, float damage )
	{
		if ( !IsOrdinary || _gibs is null || hit.Tags.Contains( BleedTag ) ) return;
		bool blast = hit.Tags.Contains( "explosion" ), bullet = hit.Tags.Contains( "bullet" );
		if ( !blast && !bullet || damage < _healthBefore * LimbDamage ) return;
		if ( bullet && hit.Weapon.IsValid() && hit.Weapon.GetComponent<Gun>() is { GunName: WeakGun } ) return;

		var parts = Gibs.None;
		bool head = hit.Tags.Contains( Gun.HeadshotTag );
		if ( blast ? DistanceTo( "j_head", hit.Origin ) <= HeadBlast : head && Health <= MaxHealth * HeadHealth ) parts |= Gibs.Head;
		// Only one of these, ever
		if ( !head && (Lost & ~Gibs.Head) == Gibs.None ) parts |= PickLimb( blast ? NearestLimb( hit.Origin ) : LimbHit( hit.Tags ), blast );
		if ( parts != Gibs.None ) Lose( parts, hit.Impulse ?? Vector3.Up, hit.Attacker );
	}

	/// <summary>Cut the head off, which nobody ordinary survives.</summary>
	internal void Behead( GameObject attacker, GameObject weapon )
	{
		if ( IsOrdinary ) Lose( Gibs.Head, Vector3.Up * 300, attacker );
		Slay( attacker, weapon, WorldPosition, Doom.None );
	}

	/// <summary>Lose something right away, on the host.</summary>
	void Lose( Gibs parts, Vector3 push, GameObject attacker )
	{
		foreach ( var part in new[] { Gibs.Head, Gibs.RightArm, Gibs.LeftArm, Gibs.RightLeg, Gibs.LeftLeg } )
			if ( Lost.HasFlag( part ) || !(_gibs?.CanLose( part ) ?? false) ) parts &= ~part;
		if ( parts == Gibs.None ) return;
		Lost |= parts;
		if ( parts.HasFlag( Gibs.Head ) )
		{
			_bleedDamage = MathF.Max( 1, MathF.Ceiling( Health * BleedShare ) );
			_bleedAttacker = attacker;
			_nextBleed = 1;
		}
		if ( (parts & Gibs.Legs) != Gibs.None && Health >= 1 ) StartCrawling();
		Tear( (int)parts, push );
	}

	float DistanceTo( string bone, Vector3 position ) => Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var place ) ? place.Position.Distance( position ) : float.MaxValue;

	static Gibs LimbHit( TagSet tags ) => tags.Contains( GunHit.RightArmTag ) ? Gibs.RightArm : tags.Contains( GunHit.LeftArmTag ) ? Gibs.LeftArm
		: tags.Contains( GunHit.RightLegTag ) ? Gibs.RightLeg : tags.Contains( GunHit.LeftLegTag ) ? Gibs.LeftLeg : Gibs.None;

	/// <summary>The limb that's closest to an explosion.</summary>
	Gibs NearestLimb( Vector3 position )
	{
		(string Bone, Gibs Limb)[] places = [("j_spine4", Gibs.None), ("j_spinelower", Gibs.None), .. new[] { "shoulder", "elbow", "wrist" }.SelectMany( x => new[] { ($"j_{x}_le", Gibs.LeftArm), ($"j_{x}_ri", Gibs.RightArm) } ),
			.. new[] { "hip", "knee", "ankle" }.SelectMany( x => new[] { ($"j_{x}_le", Gibs.LeftLeg), ($"j_{x}_ri", Gibs.RightLeg) } )];
		return places.MinBy( x => DistanceTo( x.Bone, position ) ).Limb;
	}

	Gibs PickLimb( Gibs limb, bool blast ) => limb switch
	{
		// Hits in the body sometimes take an arm
		Gibs.None => Game.Random.Int( 1 ) == 0 ? Gibs.RightArm : Gibs.None,
		Gibs.RightArm or Gibs.LeftArm => limb,
		// Bullets leave it standing unless they kill. Explosions often take both legs.
		_ when blast => Game.Random.Int( 1 ) == 0 ? Gibs.Legs : limb,
		_ when Health < 1 => Game.Random.Int( 3 ) == 0 ? Gibs.Legs : limb,
		_ => Gibs.None
	};

	bool IsCrawling => (Lost & Gibs.Legs) != Gibs.None;

	void StartCrawling()
	{
		if ( Crawls.Count == 0 ) return;
		_attack = null;
		_gait = Game.Random.FromList( Crawls );
		if ( Movement.IsValid() ) Movement.WalkSpeed = Movement.RunSpeed = _gait.Speed;
	}

	/// <summary>Those without a head don't last, on the host.</summary>
	void Bleed()
	{
		if ( !Lost.HasFlag( Gibs.Head ) || Dying || Health < 1 || !_nextBleed ) return;
		_nextBleed = 1;
		var damage = new DamageInfo { Damage = _bleedDamage, Attacker = _bleedAttacker.IsValid() ? _bleedAttacker : null, Position = EyePosition };
		damage.Tags.Add( BleedTag );
		((IDamageable)this).OnDamage( damage );
	}

	/// <summary>Everyone sees it come off. This arrives before the news of a death, so the corpse lacks it as well.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Tear( int sent, Vector3 push )
	{
		var parts = (Gibs)sent;
		_torn |= parts;
		if ( _gibs is null || !Renderer.IsValid() ) return;
		var places = new Dictionary<Gibs, Transform>();
		foreach ( var part in new[] { Gibs.Head, Gibs.RightArm, Gibs.LeftArm, Gibs.RightLeg, Gibs.LeftLeg } )
			if ( parts.HasFlag( part ) && Renderer.TryGetBoneTransform( GibSet.BoneOf( part ), out var place ) ) places[part] = place;
		Wear();
		BloodStains.Lose( Figure, Lost | _torn );
		if ( Application.IsDedicatedServer ) return;
		foreach ( var (part, place) in places )
		{
			if ( part == Gibs.Head ) LoseHead( place );
			else Throw( part, place, push );
			Smear( part, place.Position );
		}
	}

	/// <summary>Show the body without what it has lost.</summary>
	void Wear()
	{
		var lost = Lost | _torn;
		if ( _worn == lost || _gibs is null || !Renderer.IsValid() ) return;
		_worn = lost;
		if ( _gibs.Get( lost ) is not { IsValid: true, IsError: false } model ) return;
		var graph = Renderer.Animation.IsValid ? Renderer.Animation.Graph : null;
		Renderer.Model = model;
		Renderer.Animation.Graph = graph;
		_shownClip = null;
		if ( Renderer.GetComponent<ModelPhysics>( true ) is { } ragdoll ) ragdoll.Model = model;
		if ( lost.HasFlag( Gibs.Head ) && Head.IsValid() ) Head.GameObject.Enabled = false;
		// Bullets can go over those who crawl
		if ( IsCrawling && GetComponentInChildren<CapsuleCollider>( true ) is { } hull ) hull.End = Vector3.Up * MathF.Max( hull.Radius + 1, CrawlHeight );
	}

	/// <summary>Blood runs down from a wound, in front and behind.</summary>
	void Smear( Gibs part, Vector3 wound )
	{
		var (forward, size) = (WorldRotation.Forward, part == Gibs.Head ? NeckStain : StumpStain);
		var at = part == Gibs.Head ? wound + Vector3.Down * size / 3 : wound + (Renderer.WorldPosition.WithZ( wound.z ) - wound) * 0.1f + (part is Gibs.RightArm or Gibs.LeftArm ? Vector3.Up * 3 : Vector3.Up * 4);
		foreach ( var way in new[] { forward, -forward } ) BloodStains.Add( Figure, at + way * 5, -way, size );
	}

	void LoseHead( Transform neck )
	{
		EffectSystem.Play( Scene, HeadBurst, neck );
		EffectSystem.Play( Scene, HeadSplat, neck );
		Host?.Sounds?.PlayAt( "zmb_zombie_head_gib", neck.Position );
		_ = Spurt( Scene );
	}

	/// <summary>Blood pumps out of the neck a moment later, wherever that is by then.</summary>
	async Task Spurt( Scene scene )
	{
		await GameTask.DelaySeconds( SpurtDelay );
		if ( scene.IsValid() ) EffectSystem.PlayOn( scene, NeckSpurt, () => Figure is { IsValid: true } body && body.TryGetBoneTransform( "j_neck", out var place ) ? place : null );
	}

	void Throw( Gibs part, Transform place, Vector3 push )
	{
		EffectSystem.Play( Scene, LimbBurst, place );
		Host?.Sounds?.PlayAt( "zmb_death_gibs", place.Position );
		if ( _sinceLimbs > LimbWindow ) (_sinceLimbs, _limbs) = (0, 0);
		if ( ++_limbs > MostLimbs || _gibs.LimbOf( part ) is not { } model ) return;

		var limb = new GameObject( true, part.ToString() ) { WorldTransform = place.WithScale( 1 ) };
		limb.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		limb.Tags.Add( "debris", PassableTag );
		limb.AddComponent<ModelRenderer>().Model = model;
		limb.AddComponent<ModelCollider>().Model = model;
		var body = limb.AddComponent<Rigidbody>();
		body.Velocity = push.Normal * Game.Random.Float( 60, 160 ) + Vector3.Random.WithZ( 0 ) * 70 + Vector3.Up * Game.Random.Float( 120, 260 );
		body.AngularVelocity = Vector3.Random * 12;
		limb.AddComponent<TemporaryEffect>().DestroyAfterSeconds = LimbTime;
		TimeSince since = 0;
		EffectSystem.PlayOn( Scene, LimbTrail, () => limb.IsValid() && (since < DripTime || body.Velocity.Length > Resting) ? limb.WorldTransform : null );
	}

	/// <summary>Eyes glow for as long as it lives and has them.</summary>
	void Glow()
	{
		if ( _eyes is not null || Eyes is null || !_ready || !Head.IsValid() || !Head.Active || !Head.Model.IsValid() ) return;
		_eyes = EffectSystem.PlayOn( Scene, Eyes, () => this.IsValid() && !IsDying && Head.IsValid() && Head.Active && Head.TryGetBoneTransform( "j_eyeball_le", out var place ) ? place : null );
	}
}
