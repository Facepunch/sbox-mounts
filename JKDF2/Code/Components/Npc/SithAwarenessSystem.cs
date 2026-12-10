using System;
using Sandbox.Npcs;

namespace SithEngine;

public enum SithAwarenessChannel : byte
{
	/// <summary>Channel 0: footsteps, doors, ally alerts, actor deaths.</summary>
	Noise = 0,
	/// <summary>Channel 1: gunfire, explosions, civilian panic cascades.</summary>
	CombatDanger = 1,
	/// <summary>Channel 2: active live threat (ticking/flying thermal detonators).</summary>
	ActiveThreat = 2
}

public readonly record struct SithAwarenessEntry(
	SithAwarenessChannel Channel,
	Vector3 Position,
	GameObject Source,
	GameObject Emitter,
	float LevelJku,
	float RadiusUnits,
	float Timestamp,
	float ExpiresAt );

/// <summary>
/// Scene-scoped 3-channel AI awareness &amp; stimulus bus mirroring OpenJKDF2's sithAIAwareness.c
/// and bridging with S&amp;box's NpcSystem stimuli.
/// </summary>
public sealed class SithAwarenessSystem : GameObjectSystem<SithAwarenessSystem>
{
	public const float DefaultUnitScale = 400f;

	private readonly List<SithAwarenessEntry> _active = [];
	private readonly List<SithAwarenessEntry> _pendingDispatch = [];
	private float _nextDispatchTime;

	public SithAwarenessSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 5, Tick, "SithAwarenessSystem.Tick" );
	}

	public override void Dispose()
	{
		_active.Clear();
		_pendingDispatch.Clear();
		base.Dispose();
	}

	public static void Emit(
		Scene scene,
		SithAwarenessChannel channel,
		Vector3 position,
		GameObject source,
		float levelJku,
		GameObject emitter = null,
		float lifetime = 1.25f,
		string sandboxStimulusKind = null )
	{
		if ( !Networking.IsHost || scene is null || levelJku <= 0.01f )
			return;

		var sys = scene.GetSystem<SithAwarenessSystem>();
		if ( sys is null )
			return;

		float radius = levelJku * DefaultUnitScale;
		float now = Time.Now;
		var entry = new SithAwarenessEntry(
			channel,
			position,
			source,
			emitter ?? source,
			levelJku,
			radius,
			now,
			now + MathF.Max( 0.25f, lifetime ) );

		sys.Enqueue( entry );

		if ( !string.IsNullOrWhiteSpace( sandboxStimulusKind ) )
		{
			scene.GetSystem<NpcSystem>()?.EmitStimulus(
				sandboxStimulusKind,
				position,
				source,
				radius,
				MathF.Max( 0.5f, lifetime ) );
		}
	}

	/// <summary>
	/// Mirrors OpenJKDF2 sithWeapon_WeaponFireProjectile (SITH_WF_EMITAITARGETEDEVENT):
	/// warns living SithNpcs near the incoming projectile trajectory on Medium/Hard difficulty so Dodge can react.
	/// </summary>
	public static void EmitTargetedBolt(
		Scene scene,
		GameObject shooter,
		GameObject projectile,
		Vector3 origin,
		Vector3 velocity,
		int difficulty )
	{
		if ( !Networking.IsHost || scene is null || difficulty < 1 )
			return;

		float speed = velocity.Length;
		if ( speed < 100f )
			return;

		var dir = velocity / speed;
		float maxDist = MathF.Min( speed * 1.35f, 2400f );

		foreach ( var npc in scene.GetAllComponents<SithNpc>() )
		{
			if ( !npc.IsValid() || npc.Health < 1f || npc.GameObject == shooter )
				continue;

			// Ignore friendly shots if shooter is same faction and non-hostile.
			if ( shooter.IsValid() && npc.GetRelationship( shooter ).Disposition == Disposition.Friendly )
				continue;

			var npcCenter = npc.WorldPosition + Vector3.Up * (npc.EyeHeight * 0.55f);
			var toNpc = npcCenter - origin;
			float along = Vector3.Dot( toNpc, dir );
			if ( along < 24f || along > maxDist )
				continue;

			var closest = origin + dir * along;
			float perpSq = closest.DistanceSquared( npcCenter );
			float threatRad = MathF.Max( 42f, npc.AgentRadius + 26f );
			if ( perpSq > threatRad * threatRad )
				continue;

			var tr = scene.Trace.Ray( origin, npcCenter )
				.WithoutTags( "trigger", "noclip" )
				.IgnoreGameObjectHierarchy( shooter )
				.IgnoreGameObjectHierarchy( projectile )
				.Run();

			if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject != npc.GameObject && !npc.GameObject.IsDescendant( tr.GameObject ) )
				continue;

			npc.NotifyTargetedByProjectile( projectile, origin, dir );
		}
	}

	private void Enqueue( in SithAwarenessEntry entry )
	{
		if ( _active.Count >= 64 )
			_active.RemoveAt( 0 );
		_active.Add( entry );

		if ( _pendingDispatch.Count >= 48 )
			_pendingDispatch.RemoveAt( 0 );
		_pendingDispatch.Add( entry );
	}

	private void Tick()
	{
		if ( !Networking.IsHost )
			return;

		float now = Time.Now;
		for ( int i = _active.Count - 1; i >= 0; i-- )
		{
			if ( _active[i].ExpiresAt <= now )
				_active.RemoveAt( i );
		}

		if ( _pendingDispatch.Count == 0 || now < _nextDispatchTime )
			return;

		// Batch sound/awareness delivery every 0.20s (more responsive than 1.0s while matching JKDF2's sector pulse model).
		_nextDispatchTime = now + 0.20f;

		var npcs = Scene.GetAllComponents<SithNpc>().ToList();
		if ( npcs.Count == 0 )
		{
			_pendingDispatch.Clear();
			return;
		}

		foreach ( var npc in npcs )
		{
			if ( !npc.IsValid() || npc.Health < 1f )
				continue;

			var best = PickHighestPriorityEventFor( npc );
			if ( best.HasValue )
				npc.NotifyAwarenessEvent( best.Value );
		}

		_pendingDispatch.Clear();
	}

	/// <summary>
	/// Queries the highest-priority active awareness event perceivable by the given NPC
	/// (Channel 2 ActiveThreat &gt; Channel 1 CombatDanger &gt; Channel 0 Noise).
	/// </summary>
	public SithAwarenessEntry? QueryBestEventFor( SithNpc npc, float maxHearRadius )
	{
		return PickBestFromList( _active, npc, maxHearRadius );
	}

	private SithAwarenessEntry? PickHighestPriorityEventFor( SithNpc npc )
	{
		float hearRange = MathF.Max( 120f, npc.EffectiveHearRange );
		return PickBestFromList( _pendingDispatch, npc, hearRange );
	}

	private SithAwarenessEntry? PickBestFromList( List<SithAwarenessEntry> list, SithNpc npc, float hearRange )
	{
		SithAwarenessEntry? best = null;
		float bestScore = -1f;
		var npcPos = npc.EyePosition;

		for ( int i = 0; i < list.Count; i++ )
		{
			var ev = list[i];
			if ( ev.Emitter == npc.GameObject || ev.Source == npc.GameObject )
				continue;

			float maxDist = MathF.Min( ev.RadiusUnits, hearRange );
			float dist = npcPos.Distance( ev.Position );
			if ( dist > maxDist )
				continue;

			// Wall occlusion attenuates sound radius to 60% (mirroring JKDF2 adjoin distance falloff).
			if ( dist > maxDist * 0.6f && !HasClearAcousticPath( npcPos, ev.Position, npc.GameObject, ev.Source ) )
				continue;

			// Higher channel wins strictly (2 > 1 > 0), breaking ties by higher level & closer distance.
			float score = ((int)ev.Channel * 10000f) + (ev.LevelJku * 100f) - (dist * 0.05f);
			if ( score > bestScore )
			{
				bestScore = score;
				best = ev;
			}
		}

		return best;
	}

	private bool HasClearAcousticPath( Vector3 from, Vector3 to, GameObject ignoreA, GameObject ignoreB )
	{
		var tr = Scene.Trace.Ray( from, to )
			.WithoutTags( "trigger", "noclip", "npc", "player" )
			.IgnoreGameObjectHierarchy( ignoreA );

		if ( ignoreB.IsValid() )
			tr = tr.IgnoreGameObjectHierarchy( ignoreB );

		return !tr.Run().Hit;
	}
}
