namespace ModernWarfareTwo;

/// <summary>What a side can fight for: a flag to stand at, a place for a bomb, the bomb itself, a flag to steal, or a headquarters.</summary>
enum GoalKind { Flag, Site, Bomb, Banner, Headquarters }

/// <summary>Something that sides fight for. The host moves it and decides whose it is, everyone shows it.</summary>
[Title( "Modern Warfare 2 Objective" ), Category( "Modern Warfare 2" ), Icon( "flag" )]
public sealed class Goal : Component
{
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }
	[Sync( SyncFlags.FromHost )] int SentOwner { get; set; }
	[Sync( SyncFlags.FromHost )] int SentTaker { get; set; }
	/// <summary>Which one of several.</summary>
	[Sync( SyncFlags.FromHost )] public string Label { get; set; } = "";
	/// <summary>How far the other side is with it, from 0 to 1.</summary>
	[Sync( SyncFlags.FromHost )] public float Progress { get; set; }
	/// <summary>Both sides are there, so nothing happens.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsStuck { get; set; }
	/// <summary>Who has it with them.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Carrier { get; set; }
	/// <summary>There's a bomb on it that goes off then.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsArmed { get; set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil Fires { get; set; }
	/// <summary>Whether it's gone for good, or not there yet.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsOff { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsHome { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public string Shows { get; set; }

	internal GoalKind Kind { get => (GoalKind)SentKind; set => SentKind = (int)value; }
	internal Team Owner { get => (Team)SentOwner; set => SentOwner = (int)value; }
	internal Team Taker { get => (Team)SentTaker; set => SentTaker = (int)value; }
	internal Transform Home { get; set; }
	/// <summary>When it goes back by itself.</summary>
	internal TimeUntil Returns { get; set; }
	internal Guid ArmedBy { get; set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>How close one has to be.</summary>
	internal float Reach => Kind switch { GoalKind.Flag => 160, GoalKind.Headquarters => 150, GoalKind.Site => 82, _ => 64 };

	internal bool Holds( Vector3 at ) => (at - WorldPosition).WithZ( 0 ).Length < Reach && MathF.Abs( at.z - WorldPosition.z ) < 110;

	internal static Goal Put( Scene scene, GoalKind kind, GoalMark mark, Team owner, string shows )
	{
		var thing = scene.CreateObject( false );
		thing.Name = $"Objective {kind} {mark.Label}";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( EnemySoldier.PassableTag );
		var at = mark.At.WithScale( 1 );
		if ( kind is not GoalKind.Site )
		{
			var ground = scene.Trace.Ray( at.Position + Vector3.Up * 24, at.Position + Vector3.Down * 200 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
			if ( ground.Hit && !ground.StartedSolid ) at = at.WithPosition( ground.HitPosition );
		}
		thing.WorldTransform = at;
		var goal = thing.AddComponent<Goal>();
		(goal.Kind, goal.Owner, goal.Label, goal.Home, goal.Shows) = (kind, owner, mark.Label, at, shows);
		thing.Enabled = true;
		thing.NetworkSpawn();
		return goal;
	}

	/// <summary>Back to where it belongs, on the host.</summary>
	internal void GoHome()
	{
		(Carrier, IsHome) = (Guid.Empty, true);
		WorldTransform = Home;
		Transform.ClearInterpolation();
	}

	ModelRenderer _body;
	string _shown, _base;
	LiveEffect _glow;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Match.Current is not { } match ) return;
		if ( _shown != Shows )
		{
			_shown = Shows;
			_ = Show( Shows );
		}
		// The one who carries it would only have it in the way
		if ( _body.IsValid() ) _body.Enabled = !IsOff && Carrier != Match.MyId;
		var ring = Kind is GoalKind.Flag or GoalKind.Banner && !IsOff && IsHome ? match.RingOf( Owner ) : null;
		if ( ring == _base ) return;
		_base = ring;
		_glow?.Stop();
		_glow = ring is null ? null : EffectSystem.PlayOn( Scene, ring, () => this.IsValid() ? new Transform( WorldPosition + Vector3.Up, Rotation.LookAt( Vector3.Up ) ) : null );
	}

	async Task Show( string name )
	{
		if ( name is null || Mount?.FindModel( name ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() || _shown != name ) return;
		if ( !_body.IsValid() ) _body = AddComponent<ModelRenderer>( false );
		_body.Model = model;
	}

	protected override void OnDestroy() => _glow?.Stop();
}
