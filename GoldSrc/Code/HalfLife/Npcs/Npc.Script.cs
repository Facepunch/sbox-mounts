using System;
using System.Text.Json.Nodes;
using GoldSrc.Maps;
using Sandbox.Npcs.Layers;

namespace GoldSrc.HalfLife;

public partial class Npc
{

	// A map mark can be on furniture or outside the walkable mesh. Only a movement
	// command should hand the actor's transform to the navigation simulation.
	[Property, Hide] public NavMeshAgent MapNavigation { get; set; }
	internal override void HoldMapPosition()
	{
		MapNavigation = GetComponent<NavMeshAgent>( true );
		if ( !MapNavigation.IsValid() ) return;
		if ( GetComponent<NavigationLayer>( true ) is { } navigation )
			navigation.MovementMode = NavigationLayer.MovementModes.Kinematic;
		MapNavigation.UpdatePosition = false;
	}

	private Transform _scriptMark;
	[Sync( SyncFlags.FromHost )] private int ScriptApproach { get; set; }
	private StudioSequence ScriptGait => ScriptApproach switch { 1 => _walk, 2 => _run, _ => null };
	private string _pendingScript;
	internal override bool PerformingScript => _script.IsValid();
	private ScriptedSequence _script;
	private GameObject _scriptActivator;
	private SavedState _resume;
	private Vector3? _navigationEntry;
	private bool _needsNavigationEntry;

	internal sealed class SavedState
	{
		public bool TriggerFired { get; set; }
		public bool? FollowingPlayer { get; set; }
		public bool? WaitingForTrigger { get; set; }
		public int? FlightGoal { get; set; }
		public Gonarch.SavedRoute Route { get; set; }
		public Nihilanth.SavedPower Power { get; set; }
		public string Idle { get; set; }
		public int Sequence { get; set; } = -1;
		public int Activator { get; set; } = -1;
		public bool PlayerActivated { get; set; }
		public int Approach { get; set; }
		public float Elapsed { get; set; }
		public int NextEvent { get; set; }
	}

	internal override JsonNode CaptureCheckpoint() => Json.ToNode( CaptureState() );

	internal override void RestoreCheckpoint( JsonNode snapshot, MapState map, PlayerController player )
	{
		if ( snapshot is not null ) RestoreState( Json.FromNode<SavedState>( snapshot ), map, player );
	}

	internal virtual SavedState CaptureState() => _resume ?? new()
	{
		TriggerFired = GetComponent<NpcTrigger>( true ) is { Enabled: false },
		Idle = ScriptedIdle,
		Sequence = _script.IsValid() ? _script.EntityIndex : -1,
		Activator = _scriptActivator.IsValid() ? _scriptActivator.GetComponentInParent<MapEntity>()?.EntityIndex ?? -1 : -1,
		PlayerActivated = _scriptActivator.IsValid() && _scriptActivator.GetComponentInParent<PlayerController>().IsValid(),
		Approach = ScriptApproach,
		Elapsed = _action is null ? 0 : (float)ActionStart,
		NextEvent = _action is null ? 0 : _nextEvent
	};

	internal virtual void RestoreState( SavedState saved, MapState map, PlayerController player )
	{
		if ( GetComponent<NpcTrigger>( true ) is {} trigger ) trigger.Enabled = !saved.TriggerFired;
		ScriptedIdle = saved.Idle;
		if ( saved.Sequence < 0 ) return;
		var script = map.Entities.OfType<ScriptedSequence>().FirstOrDefault( x => x.IsValid() && x.EntityIndex == saved.Sequence );
		if ( !script.IsValid() ) return;
		var activator = saved.PlayerActivated ? player?.GameObject : saved.Activator < 0 ? null
			: map.Entities.FirstOrDefault( x => x.IsValid() && x.EntityIndex == saved.Activator )?.GameObject;
		StartScript( script, activator, saved );
	}

	internal override void StartScript( ScriptedSequence script, GameObject activator ) => StartScript( script, activator, null );

	private void StartScript( ScriptedSequence script, GameObject activator, SavedState resume )
	{
		if ( !Networking.IsHost || Health <= 0 ) return;
		Movement?.Stop();
		InterruptAction();
		_script = script;
		_scriptActivator = activator;
		_resume = resume;
		_scriptMark = script.WorldTransform;
		ScriptApproach = resume?.Approach ?? script.MoveTo;
		_navigationEntry = null;
		_needsNavigationEntry = ScriptApproach is 1 or 2 && Definition.Movement == NpcMovement.Ground && MapNavigation.IsValid();
		ScriptedIdle = null;
		if ( resume is null && ScriptApproach == 4 )
		{
			HoldMapPosition();
			if ( GetComponent<Rigidbody>() is { MotionEnabled: true } body )
			{
				body.Velocity = Vector3.Zero;
				body.AngularVelocity = Vector3.Zero;
			}
			WorldPosition = _scriptMark.Position;
			WorldRotation = _scriptMark.Rotation;
			Transform.ClearInterpolation();
		}
		_pendingScript = script.PlaySequence;
	}

	internal override bool CanSpeakMapSentence( bool followersOnly, bool interrupt ) => Health > 0 && !followersOnly;

	internal override void SpeakMapSentence( string sentence, float duration, GameObject listener, float volume, float attenuation, bool silenceFriends )
	{
		_audio?.EmitSentence( sentence, WorldPosition, volume, VoicePitch, this, attenuation );
	}

	protected virtual bool FaceScriptMark( Rotation mark )
	{
		WorldRotation = Rotation.FromYaw( mark.Yaw() );
		return true;
	}

	private void UpdateScript()
	{
		if ( ScriptGait is {} gait && Movement.IsValid() )
		{
			// Damage stops the approach to play a flinch. Finish it before resuming the route.
			if ( AdvanceAction() ) return;
			if ( _needsNavigationEntry )
			{
				if ( !_script.Map.NavigationReady ) return;
				_navigationEntry = Movement.ProjectPoint( WorldPosition );
				_needsNavigationEntry = false;
			}
			if ( Movement.Status == MovementLayer.MovementStatus.Failed ) Movement.Stop();
			if ( !Movement.MoveTarget.HasValue )
			{
				if ( WalkOntoMesh( gait ) || _nextMove > 0 ) return;
				_nextMove = 0.25f;
				MoveToward( _scriptMark.Position, 8, gait.GroundSpeed > 0 ? gait.GroundSpeed / Definition.Speed : 1 );
				return;
			}
			if ( Movement.Status != MovementLayer.MovementStatus.Arrived ) return;
			Movement.Stop();
			WorldRotation = _scriptMark.Rotation;
		}
		if ( ScriptApproach == 5 && !FaceScriptMark( _scriptMark.Rotation ) ) return;
		ScriptApproach = 0;

		if ( _pendingScript is not null )
		{
			if ( Find( _pendingScript ) is { } clip )
			{
				if ( Definition.Movement == NpcMovement.Ground && GetComponent<Rigidbody>() is { } body ) body.Gravity = false;
				PlayAction( clip );
				if ( _resume is {} saved )
				{
					ActionStart = saved.Elapsed;
					_nextEvent = saved.NextEvent;
				}
			}
			_pendingScript = null;
		}
		_resume = null;
		var clipAtEnd = _action;
		if ( AdvanceAction() ) return;
		var script = _script;
		var activator = _scriptActivator;
		if ( Definition.Movement == NpcMovement.Ground && GetComponent<Rigidbody>() is { } groundBody ) groundBody.Gravity = true;
		_script = null;
		_scriptActivator = null;
		ScriptedIdle = null;
		script.Finish( activator );
		if ( clipAtEnd?.Events.LastOrDefault( e => e.Index is 1000 or 1010 ).Index == 1000 )
		{
			FadeCorpse = !script.LeaveCorpse;
			NpcCorpse.Spawn( this, clipAtEnd, anchored: true, atEnd: true );
			GameObject.Destroy();
		}
	}

	// Actors can start on a scripted mark just outside the eroded edge of the navmesh.
	// Walk the clear entry segment at the clip's speed before handing position to the agent.
	private bool WalkOntoMesh( StudioSequence gait )
	{
		if ( _navigationEntry is not {} entry ) return false;
		var delta = (entry - WorldPosition).WithZ( 0 );
		float step = (gait.GroundSpeed > 0 ? gait.GroundSpeed : Definition.Speed) * Time.Delta;
		if ( delta.Length > 1 && step > 0 )
		{
			var next = WorldPosition + delta.Normal * Math.Min( step, delta.Length );
			var radius = Definition.Radius;
			var hull = new BBox( new Vector3( -radius, -radius, 1 ), new Vector3( radius, radius, Definition.Height ) );
			if ( !Scene.Trace.Box( hull, WorldPosition, next ).WithTag( "world" ).Run().Hit )
			{
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( delta ), Movement.TurnSpeed * Time.Delta );
				WorldPosition = next;
				return true;
			}
		}
		_navigationEntry = null;
		return false;
	}
}
