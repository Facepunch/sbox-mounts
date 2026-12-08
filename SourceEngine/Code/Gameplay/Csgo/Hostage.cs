using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Source1.Csgo;

[Title( "CS:GO Hostage" )]
public sealed class Hostage : BaseNpc, Component.IPressable
{
	internal const string GroundModel = "models/hostage/hostage_varianta.mdl";
	const string CarryModel = "models/hostage/hostage_carry.mdl";
	[Sync( SyncFlags.FromHost )] public PlayerController Carrier { get; private set; }

	readonly AnimationPlayer _animation = new();
	static readonly (string, bool)[] Waiting = [("Bound_Hands_Idle", true)];
	static readonly (string, bool)[] Carried = [("idle", true)];

	protected override BaseSchedule SelectSchedule() => GetSchedule<IdleSchedule>();

	bool IPressable.CanPress( IPressable.Event e ) => Health > 0 && !Carrier.IsValid();
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Carry hostage", "person", null );
	bool IPressable.Press( IPressable.Event e ) { PickUp( e.Source.GameObject ); return true; }

	[Rpc.Host]
	void PickUp( GameObject source )
	{
		if ( Health <= 0 || Carrier.IsValid() || Npcs.FollowPlayer( source, WorldPosition ) is not { } actor || !IsLiveTarget( actor ) ) return;
		var player = actor.GetComponent<PlayerController>();
		if ( Scene.GetAllComponents<Hostage>().Any( h => h.Carrier == player ) ) return;
		Carrier = player;
		SetCarried( true );
		if ( Scene.GetAllComponents<HostageRescueZone>().Any( zone => zone.Contains( actor ) ) ) GameObject.Destroy();
	}

	void SetCarried( bool carried )
	{
		GetComponentInChildren<BoxCollider>( true ).Enabled = !carried;
		Renderer.GetComponent<MountedModel>().SpawnModel = carried ? CarryModel : GroundModel;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Carrier is not null )
		{
			if ( Carrier.IsValid() && IsLiveTarget( Carrier.GameObject ) )
			{
				WorldPosition = Carrier.WorldPosition;
				WorldRotation = Rotation.FromYaw( Carrier.EyeAngles.yaw );
			}
			else
			{
				Carrier = null;
				var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * 128 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger" ).Run();
				if ( ground.Hit ) WorldPosition = ground.EndPosition;
				SetCarried( false );
			}
		}
		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() || Renderer.Model is null ) return;
		var choices = Carrier.IsValid() ? Carried : Waiting;
		if ( !_animation.Ensure( Renderer, choices, choices[0].Item1 ) ) return;
		_animation.Play( choices[0].Item1 );
		_animation.Tick();
	}

	protected override void OnDestroy()
	{
		_animation.Dispose();
		base.OnDestroy();
	}
}

public sealed class HostageRescueZone : PlayerTrigger
{
	internal bool Contains( GameObject actor ) => Occupants.Contains( actor );

	protected override void OccupancyChanged( GameObject actor, bool inside )
	{
		if ( inside && Networking.IsHost && actor.GetComponent<PlayerController>() is { } player )
			Scene.GetAllComponents<Hostage>().FirstOrDefault( h => h.Carrier == player )?.GameObject.Destroy();
	}
}
