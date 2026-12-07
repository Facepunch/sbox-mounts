using System;

namespace GoldSrc.HalfLife;

[Hide]
[Alias( "GoldSrc.HalfLifeNpcCorpse" )]
public class NpcCorpse : Component
{
	[Property, Hide] public string MountIdent { get; set; } = "hl1";
	[Property] public string ModelPath { get; set; }
	[Property] public float ModelOriginHeight { get; set; }
	[Property, Hide] public float FrozenPose { get; set; } = -1;
	[Property] public string DeathSequence { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public ulong BodyGroups { get; set; }
	[Property] public string MaterialGroup { get; set; }
	[Property] public Color Tint { get; set; } = Color.White;
	[Sync( SyncFlags.FromHost )] protected TimeSince Age { get; set; }

	[Property] public bool FadeOnDeath { get; set; }
	TimeSince? _fadeAge;

	readonly StudioSequenceEvents _sequenceEvents = new();
	StudioSequence _sequence, _loop, _final;
	float _introDuration;
	bool _finishing, _poseStarted;
	int _nextEvent;
	[Sync( SyncFlags.FromHost )] protected float FinalStart { get; set; } = -1;
	NpcAudio _audio;
	protected Vector3 Velocity { get; set; }
	BBox _hull;
	bool _anchored;
	TimeUntil _checkSupport;
	[Sync( SyncFlags.FromHost )] protected bool Landed { get; private set; }

	static GameObject Create( Npc npc, out SkinnedModelRenderer renderer, bool canGib = true )
	{
		var go = new GameObject( false, $"{npc.GameObject.Name} Corpse" );
		go.Tags.Add( "ragdoll", "removable" );
		go.WorldTransform = npc.Renderer.WorldTransform;
		renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = npc.Renderer.Model;
		npc.AddCorpseEffects( go );

		if ( canGib && npc.Definition.Gibs != GibSet.None )
		{
			CorpseDamage.Attach( go, renderer, npc.MaxHealth * 0.5f, npc.Definition.Gibs, npc.Definition.Blood );
			var hitboxes = go.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = go;
		}
		return go;
	}

	internal static GameObject SpawnRagdoll( Npc npc )
	{
		var go = Create( npc, out var renderer );
		renderer.CopyFrom( npc.Renderer );
		renderer.UseAnimGraph = false;
		var physics = go.AddComponent<ModelPhysics>();
		physics.Renderer = renderer;
		physics.Model = renderer.Model;
		using ( npc.Scene.BatchGroup() ) go.Enabled = true;
		physics.CopyBonesFrom( npc.Renderer, true );
		go.NetworkSpawn( true, null );
		return go;
	}

	internal static GameObject Spawn( Npc npc, StudioSequence sequence, bool anchored = false, Vector3? velocity = null, float? frozenPose = null )
	{
		var source = npc.Renderer;
		var go = Create( npc, out var renderer, canGib: !frozenPose.HasValue );
		renderer.UseAnimGraph = true;

		var corpse = npc.AddCorpseComponent( go );
		corpse.MountIdent = npc.Definition.Mount;
		corpse.ModelPath = npc.ModelPath;
		corpse.ModelOriginHeight = npc.ModelOriginHeight;
		corpse.FrozenPose = frozenPose ?? -1;
		corpse.FadeOnDeath = npc.FadeCorpse;
		corpse.DeathSequence = sequence.Name;
		corpse.Renderer = renderer;
		corpse.BodyGroups = source.BodyGroups;
		corpse.MaterialGroup = source.MaterialGroup;
		corpse.Tint = frozenPose.HasValue ? new Color( 128f / 255, 192f / 255, 1, source.Tint.a ) : source.Tint;
		corpse.Age = 0;
		if ( !frozenPose.HasValue && npc.Definition.Gibs != GibSet.None ) CorpseDamage.AddTriggerHull( go );
		var radius = npc.Definition.Radius;
		corpse._hull = new BBox( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, npc.Definition.Height ) );
		corpse.Velocity = velocity ?? (npc.GetComponent<Rigidbody>() is { MotionEnabled: true } body ? body.Velocity : Sandbox.Npcs.BaseNpc.GetVelocity( npc.GameObject ));
		corpse._anchored = corpse.Landed = anchored;
		corpse.StartPose();
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return go;
	}

	internal virtual string PoseName => null;
	internal virtual float PoseTime => 0;
	internal virtual string LoopSequence => null;
	internal virtual string FinalSequence => null;
	internal virtual bool WaitForFloor => false;
	internal virtual float GravityScale => 1;
	internal virtual void SetBody() { }
	internal virtual bool PlayEventsOnClients => false;
	internal virtual void HandleEvent( int id ) { }

	protected override void OnStart() => StartPose();

	void StartPose()
	{
		if ( _poseStarted || !Renderer.IsValid() ) return;
		if ( !Sandbox.Mounting.MountUtility.TryParse( ModelPath, out string ident ) ||
			Sandbox.Mounting.Directory.Get( ident ) is not GameMount mount || mount.GetByPath( ModelPath ) is not ModelLoader loader ) return;

		// Hotloading the mount can give an existing actor a fresh loader for its corpse.
		loader.EnsureNpcAnimations();
		var desired = PoseName ?? DeathSequence;
		_sequence = loader.Sequences.FirstOrDefault( x => string.Equals( x.Name, desired, StringComparison.OrdinalIgnoreCase ) );
		if ( _sequence is null ) return;

		_audio = mount.NpcAudio;
		if ( PoseName is null ) Renderer.BodyGroups = BodyGroups;
		Renderer.MaterialGroup = MaterialGroup;
		Renderer.Tint = Tint;
		SetBody();

		_introDuration = _sequence.Duration;
		if ( LoopSequence is { } loop )
			_loop = loader.Sequences.FirstOrDefault( x => string.Equals( x.Name, loop, StringComparison.OrdinalIgnoreCase ) );
		if ( FinalSequence is { } final )
			_final = loader.Sequences.FirstOrDefault( x => string.Equals( x.Name, final, StringComparison.OrdinalIgnoreCase ) && x != _sequence );
		Renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( _sequence, _loop, _final );
		// A late join starts at the current phase, with earlier animation events already consumed.
		if ( FinalStart >= 0 && _final is not null )
		{
			_sequence = _final;
			_finishing = true;
		}
		else if ( _loop is not null && !Landed && Age >= _introDuration ) _sequence = _loop;
		var time = SequenceTime();
		Renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, _sequence.Name, persist: true );
		var poseTime = FrozenPose >= 0 ? FrozenPose : PoseName is null ? time / _sequence.Duration : PoseTime;
		Renderer.Animation.Parameters.Set( _sequence.TimeParameter, poseTime, persist: true );
		_poseStarted = true;

		if ( PoseName is not null || FrozenPose >= 0 ) _sequence = null;
		else _sequenceEvents.Reset( _sequence, time, time <= 0.1f );
	}

	protected override void OnUpdate()
	{
		if ( _fadeAge is {} fade )
		{
			float alpha = Math.Max( 0, 1 - (int)((float)fade * 10) * (7f / 255) );
			Renderer.Tint = Renderer.Tint.WithAlpha( alpha );
			if ( Networking.IsHost && (float)fade >= 3.9f ) GameObject.Destroy();
			return;
		}
		if ( FrozenPose >= 0 )
		{
			if ( Renderer.IsValid() && Age >= 10 ) BeginFade();
			return;
		}
		if ( _sequence is null || !Renderer.IsValid() || !Renderer.Animation.IsValid )
			return;

		if ( _final is not null && !_finishing )
		{
			if ( Networking.IsHost && FinalStart < 0 && Age >= _introDuration && (!WaitForFloor || Landed) ) FinalStart = Age;
			var next = FinalStart >= 0 ? _final : !Landed && Age >= _introDuration ? _loop : null;
			if ( next is not null && next != _sequence )
			{
				_finishing = next == _final;
				_sequence = next;
				_nextEvent = 0;
				Renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, _sequence.Name );
				_sequenceEvents.Reset( _sequence, 0, true );
			}
		}
		var looping = _sequence == _loop;
		var time = SequenceTime();
		Renderer.Animation.Parameters.Set( _sequence.TimeParameter, time / _sequence.Duration );
		_sequenceEvents.Update( _audio, Renderer, time, looping, grounded: Landed );
		if ( Networking.IsHost || PlayEventsOnClients )
		{
			while ( _nextEvent < _sequence.Events.Length && _sequence.Events[_nextEvent].Frame <= time * _sequence.Description.Fps )
				HandleEvent( _sequence.Events[_nextEvent++].Index );
		}
		if ( time >= _sequence.Duration && (_final is null || _finishing) )
		{
			if ( FadeOnDeath )
			{
				BeginFade();
			}
			else if ( Networking.IsHost && GetComponent<CorpseDamage>().IsValid() )
				Scene.GetSystem<Sandbox.Npcs.NpcSystem>().EmitStimulus( "carcass", WorldPosition, GameObject, 384, 30 );
			_sequence = null;
		}
	}

	void BeginFade()
	{
		Gib.SetFadeEnabled( Renderer, true );
		if ( GetComponent<ModelHitboxes>() is {} hitboxes ) hitboxes.Enabled = false;
		_fadeAge = 0;
	}

	float SequenceTime() => _sequence == _loop ? ((float)Age - _introDuration) % _sequence.Duration
		: Math.Clamp( (float)Age - (_finishing ? FinalStart : 0), 0, _sequence.Duration );

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _anchored )
			return;

		var offset = Vector3.Up * ModelOriginHeight;
		var feet = WorldPosition - offset;
		if ( Landed )
		{
			if ( _checkSupport > 0 ) return;
			_checkSupport = 0.25f;
			var support = TraceHull( feet, feet + Vector3.Down );
			if ( support.Hit && support.Normal.z > 0.7f ) return;
			Landed = false;
		}

		Velocity += Scene.PhysicsWorld.Gravity * (GravityScale * Time.Delta);
		var next = feet + Velocity * Time.Delta;
		var hit = TraceHull( feet, next );
		if ( !hit.Hit )
		{
			WorldPosition = next + offset;
			return;
		}

		Landed = hit.Normal.z > 0.7f;
		if ( Landed )
		{
			WorldPosition = hit.EndPosition + offset;
			Velocity = Vector3.Zero;
			return;
		}

		WorldPosition = hit.EndPosition + offset + hit.Normal * 0.03125f;
		Velocity -= hit.Normal * MathF.Min( 0, Velocity.Dot( hit.Normal ) );
	}

	internal virtual SceneTrace TraceMovement( Vector3 from, Vector3 to ) => Scene.Trace.Box( _hull, from, to );

	SceneTraceResult TraceHull( Vector3 from, Vector3 to ) => TraceMovement( from, to )
		.IgnoreGameObjectHierarchy( GameObject )
		.WithoutTags( "npc", "player", "playercontroller", "ragdoll", "trigger", "nocollide_props", "debris" )
		.Run();
}
