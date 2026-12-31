namespace IWEngine.CallOfDuty;

/// <summary>Something that a match is about: a flag, a radio, a place for a bomb. The host decides about it, everyone sees it.</summary>
[Hide]
public sealed class Goal : Component, Component.IDamageable
{
	/// <summary>What it looks like, by the game's name for that, or nothing.</summary>
	[Sync( SyncFlags.FromHost )] public string ModelName { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsSolid { get; set; }
	internal Team Owner { get => (Team)SentOwner; set => SentOwner = (int)value; }
	[Sync( SyncFlags.FromHost )] int SentOwner { get; set; }
	/// <summary>What the compass shows for each side.</summary>
	[Sync( SyncFlags.FromHost )] public string AlliesIcon { get; set; }
	[Sync( SyncFlags.FromHost )] public string AxisIcon { get; set; }
	/// <summary>What tells about it at the top of the screen, for those that a match has several of.</summary>
	[Sync( SyncFlags.FromHost )] public string RowIcon { get; set; }
	/// <summary>How well it is, up to 1, or below zero when that doesn't matter.</summary>
	[Sync( SyncFlags.FromHost )] public float Condition { get; set; } = -1;
	/// <summary>Whoever carries it, or nobody.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Carrier { get; set; }
	/// <summary>How far along somebody is with it, what they do, and who sees that: someone, or all of a side who are there.</summary>
	[Sync( SyncFlags.FromHost )] public float Progress { get; set; }
	[Sync( SyncFlags.FromHost )] public string Work { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid Worker { get; set; }
	[Sync( SyncFlags.FromHost )] public int WorkingTeam { get; set; }
	/// <summary>What those of each side can read who are close to it.</summary>
	[Sync( SyncFlags.FromHost )] public string AlliesHint { get; set; }
	[Sync( SyncFlags.FromHost )] public string AxisHint { get; set; }
	[Sync( SyncFlags.FromHost )] public float Reach { get; set; } = 60;
	/// <summary>What it sounds like all the time.</summary>
	[Sync( SyncFlags.FromHost )] public string Loop { get; set; }

	/// <summary>Where it belongs.</summary>
	internal Transform Home { get; set; }
	internal MapThing Thing { get; set; }
	internal Action<DamageInfo> Hurt { get; set; }
	/// <summary>Since when it lies around.</summary>
	internal TimeSince SinceDropped { get; set; } = 0;
	internal bool IsHome => Carrier == Guid.Empty && WorldPosition.Distance( Home.Position ) < 2;

	public float Health { get; set; } = 1;
	public float MaxHealth => 1;

	string _shown, _heard;
	ModelRenderer _renderer;
	ModelCollider _collider;
	SoundHandle _sound;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static Goal Put( Scene scene, string name, Transform at, string model, MapThing thing = null )
	{
		var goal = new GameObject( true, name ) { WorldTransform = at.WithScale( 1 ), NetworkMode = NetworkMode.Object }.AddComponent<Goal>();
		goal.GameObject.Flags |= GameObjectFlags.NotSaved;
		goal.GameObject.Tags.Add( "world" );
		(goal.Home, goal.ModelName, goal.Thing) = (at, model, thing);
		if ( thing is { Class: "trigger_multiple" } && Match.Current?.Map is { } map ) goal.AreaNumber = Array.IndexOf( map.Things, thing );
		goal.GameObject.NetworkSpawn();
		return goal;
	}

	/// <summary>The area around it, which everyone finds in their own copy of the map.</summary>
	[Sync( SyncFlags.FromHost )] public int AreaNumber { get; set; } = -1;
	internal MapThing AreaOn( MapFiller map ) => AreaNumber < 0 ? null : map?.Things.ElementAtOrDefault( AreaNumber );

	internal string IconFor( Team team ) => team == Team.Axis ? AxisIcon : AlliesIcon;
	internal void SetIcon( string icon ) => (AlliesIcon, AxisIcon) = (icon, icon);
	internal void SetHint( Team team, string text )
	{
		if ( team == Team.Axis ) AxisHint = text;
		else AlliesHint = text;
	}

	internal void StopWork() => (Progress, Work, Worker, WorkingTeam) = (0, null, Guid.Empty, 0);

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost ) Hurt?.Invoke( damage );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Mount is not { IsMounted: true } mount ) return;
		if ( _shown != ModelName ) _ = Show( mount, ModelName );
		if ( _collider.IsValid() && _collider.Enabled != (IsSolid && _renderer?.Model is not null) ) _collider.Enabled = IsSolid;
		if ( _heard != Loop || Loop is not null && _sound is not { IsValid: true, IsStopped: false } )
		{
			_sound?.Stop();
			_sound = (_heard = Loop) is null ? null : mount.Sounds?.Play( Loop, GameObject, Vector3.Zero );
		}
	}

	async Task Show( GameMount mount, string name )
	{
		_shown = name;
		var model = mount.FindModel( name ) is { } path ? await PreparedModel.LoadAsync( path ) : null;
		if ( !this.IsValid() || _shown != name ) return;
		if ( !_renderer.IsValid() )
		{
			var look = new GameObject( GameObject, true, "Model" ) { NetworkMode = NetworkMode.Never };
			_renderer = look.AddComponent<ModelRenderer>();
			_collider = look.AddComponent<ModelCollider>( false );
			_collider.Static = true;
		}
		_renderer.Enabled = model is { IsValid: true, IsError: false };
		if ( _renderer.Enabled ) _renderer.Model = _collider.Model = model;
	}

	protected override void OnPreRender()
	{
		if ( !_renderer.IsValid() ) return;
		var look = _renderer.GameObject;
		if ( Carrier == Guid.Empty || Match.Current?.BodyOf( Carrier ) is not { } body )
		{
			look.LocalTransform = global::Transform.Zero;
			return;
		}
		// On the back, where the one who carries it doesn't see it
		var turn = Rotation.FromYaw( Match.FacingOf( body ) );
		look.WorldTransform = new Transform( body.WorldPosition + turn * new Vector3( -9, 0, 22 ), turn * Rotation.FromPitch( -8 ) );
		_renderer.RenderType = Carrier == Match.MyId ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
	}

	protected override void OnDisabled() => _sound?.Stop();
}
