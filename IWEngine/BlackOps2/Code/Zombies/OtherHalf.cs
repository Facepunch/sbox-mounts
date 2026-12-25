namespace BlackOps2;

/// <summary>The body of someone with Who's Who, who is somewhere else meanwhile. Help it in time to get everything back.</summary>
[Hide]
public sealed class OtherHalf : Component
{
	internal const float LastsFor = 45;
	const float Reach = 65, HelpTime = 3, QuickHelpTime = 1.5f;

	[Property, Sync( SyncFlags.FromHost )] public Guid OwnerId { get; set; }
	[Property] public Soldier Who { get => (Soldier)SentWho; set => SentWho = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentWho { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Left { get; set; } = LastsFor;
	/// <summary>How far whoever helps is, from 0 to 1.</summary>
	[Property, Sync( SyncFlags.FromHost )] public float Helped { get; set; }

	/// <summary>Its owner is a ghost meanwhile, and the host tells how long that lasts.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool IsSpirit { get; set; }

	/// <summary>What they get back. Only the host knows.</summary>
	internal ZombiesMode.Gear Gear { get; private set; }

	PlayerController _helper;
	SkinnedModelRenderer _body;
	Formats.ZoneAnimation _clip;
	float _time;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static void Leave( PlayerController player, ZombiesMode.Gear gear, bool spirit = false )
	{
		var thing = player.Scene.CreateObject();
		thing.Name = "Other Half";
		thing.Flags |= GameObjectFlags.NotSaved;
		var ground = player.Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 20, player.WorldPosition + Vector3.Down * 400 ).IgnoreDynamic().IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		thing.WorldTransform = new Transform( ground.Hit ? ground.HitPosition : player.WorldPosition, Rotation.FromYaw( player.EyeAngles.yaw ) );
		var half = thing.AddComponent<OtherHalf>();
		half.OwnerId = player.Network.OwnerId;
		half.Who = player.GetComponent<SoldierBody>()?.Who ?? Soldier.Avatar;
		half.Gear = gear;
		half.IsSpirit = spirit;
		thing.NetworkSpawn();
	}

	internal float TimeFor( PlayerController player ) => ZombiesMode.IsGhost( player ) ? 1 : ZombiesMode.Has( player, Perk.QuickRevive ) ? QuickHelpTime : HelpTime;
	internal bool IsNear( PlayerController player ) => player.IsValid() && player.WorldPosition.Distance( WorldPosition ) < Reach;

	[Rpc.Host]
	internal void Help( PlayerController player, bool starts )
	{
		if ( !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( starts && !_helper.IsValid() && IsNear( player ) ) _helper = player;
		else if ( !starts && _helper == player ) _helper = null;
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer ) _ = Lie();
	}

	/// <summary>Lie there like someone who went down.</summary>
	async Task Lie()
	{
		if ( Mount is not { Clips.Count: > 0 } mount || !mount.Clips.TryGetValue( Hold.Pistol, out var clips ) ) return;
		var who = Who != Soldier.Avatar ? Who : Enum.GetValues<Soldier>().FirstOrDefault( x => x != Soldier.Avatar && Soldiers.ModelOf( mount, x ) is not null );
		if ( Soldiers.ModelOf( mount, who ) is not { } path ) return;
		var model = await ModelLoader.LoadPreparedAsync( path );
		var graph = await clips.LoadAsync();
		if ( !this.IsValid() || !model.IsValid() || model.IsError || graph is null ) return;
		var visual = new GameObject( GameObject, true, "Body" );
		visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_body = visual.AddComponent<SkinnedModelRenderer>();
		_body.UseAnimGraph = true;
		_body.Model = model;
		_body.Animation.Graph = graph;
		_clip = clips.Poses.GetValueOrDefault( Pose.BledOut ) ?? clips.Poses.GetValueOrDefault( Pose.Down );
	}

	protected override void OnUpdate()
	{
		if ( _body.IsValid() && _clip is not null && _body.Animation.IsValid )
		{
			_time += Time.Delta;
			_body.Animation.Parameters.Set( SoldierGraph.Pose, _clip.Name );
			_body.Animation.Parameters.Set( ClipGraph.TimeOf( _clip.Name ), _clip.Duration <= 0 ? 0 : _clip.Looping ? _time / _clip.Duration % 1 : MathF.Min( 1, _time / _clip.Duration ) );
			_body.Animation.Parameters.Set( SoldierGraph.GestureWeight, 0f );
			_body.Animation.Parameters.Set( SoldierGraph.Aim, 0f );
		}
		if ( Networking.IsHost ) Tend();
	}

	void Tend()
	{
		if ( _helper.IsValid() && IsNear( _helper ) && !ZombiesMode.IsDown( _helper ) )
		{
			Helped += Time.Delta / TimeFor( _helper );
			if ( Helped >= 1 ) ZombiesMode.Current?.Rejoin( this );
			return;
		}
		_helper = null;
		Helped = 0;
		if ( !IsSpirit ) Left -= Time.Delta;
		// Gone, or nobody is left to come back for it
		if ( Left <= 0 && !IsSpirit || !ZombiesMode.Alive( Scene ).Any( x => x.Network.OwnerId == OwnerId ) ) GameObject.Destroy();
	}
}
