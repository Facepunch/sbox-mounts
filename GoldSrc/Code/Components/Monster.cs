using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoldSrc.Maps;

/// <summary>
/// Connects a BSP actor to map inputs and scripted sequences.
/// </summary>
[Category( "GoldSrc" )]
[Icon( "person" )]
public class Monster : MapEntity
{
	[Property, Hide] public bool SpawnedByMaker { get; set; }
	[Property, Hide] public bool FromPreviousMap { get; set; }
	[Property, Hide] public string SourceClass { get; set; }
	[Property, Hide] public string SourceMap { get; set; }
	[Property, Hide] public int SourceIndex { get; set; } = -1;

	internal Monster PrepareTransfer( GameObject holder, string source )
	{
		var clone = GameObject.Clone( new CloneConfig { Parent = holder, StartEnabled = false } );
		clone.BreakFromPrefab();
		var actor = clone.GetComponent<Monster>( true );
		actor.SourceMap = SourceMap ?? source;
		actor.SourceIndex = SourceMap is null ? EntityIndex : SourceIndex;
		actor.Npc.Health = Npc.Health;
		return actor;
	}

	internal void Arrive( Landmark next, string destination, Vector3 offset, Rotation rotation )
	{
		// On a return trip keep the original BSP entity and all its wired inputs.
		var actor = SourceMap == destination && SourceIndex >= 0
			? next.Map.Entities.OfType<Monster>().FirstOrDefault( m => m.EntityIndex == SourceIndex ) : null;
		if ( actor is null )
		{
			actor = this;
			GameObject.SetParent( next.Map.GameObject, false );
			GameObject.Flags &= ~GameObjectFlags.NotSaved;
			Map = next.Map;
			FromPreviousMap = true;
			EntityIndex = -1;
			next.Map.Entities.Add( this );
		}
		actor.Npc.Health = Npc.Health;
		actor.WorldPosition = next.WorldPosition + offset;
		actor.WorldRotation = rotation;
		actor.Transform.ClearInterpolation();
		actor.GameObject.Enabled = true;
	}

	internal static Monster CloneSpawn( GameObject prefab, MapState map, Transform transform, string name )
	{
		var child = prefab.Clone( transform, startEnabled: false );
		child.SetParent( map.GameObject, true );
		child.Name = name;
		var actor = child.AddComponent<Monster>();
		actor.Map = map;
		actor.SpawnedByMaker = true;
		actor.Npc = child.GetComponent<HalfLife.Npc>( true );
		actor.Renderer = actor.Npc?.Renderer;
		return actor;
	}

	protected override void OnDestroy()
	{
		if ( (SpawnedByMaker || FromPreviousMap) && Map.IsValid() ) Map.Entities.Remove( this );
	}

	[Property] public HalfLife.Npc Npc { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>
	/// The looping sequence the monster sits in when nothing else is driving it - its
	/// scripted_sequence's "m_iszIdle", or the model's own idle when there's no script.
	/// </summary>
	[Property] public string IdleSequence { get; set; }

	[Property] public string DamageTarget { get; set; }
	[Property] public string DeathTarget { get; set; }
	[Property, Hide] public int TriggerCondition { get; set; }
	[Property, Hide] public string TriggerTarget { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( Npc is ConditionZeroDeletedScenes.CampaignMiniTurret turret ) turret.UsePower( null );
		else if ( Npc is ConditionZeroDeletedScenes.CampaignGunship gunship ) gunship.StartFlight();
		else base.Trigger( activator );
	}

	public override void TurnOn( GameObject activator = null )
	{
		if ( Npc is ConditionZeroDeletedScenes.CampaignMiniTurret turret ) turret.UsePower( true );
		else if ( Npc is ConditionZeroDeletedScenes.CampaignGunship gunship ) gunship.StartFlight();
		else base.TurnOn( activator );
	}

	public override void TurnOff( GameObject activator = null )
	{
		if ( Npc is ConditionZeroDeletedScenes.CampaignMiniTurret turret ) turret.UsePower( false );
		else if ( Npc is ConditionZeroDeletedScenes.CampaignGunship gunship ) gunship.StartFlight();
		else base.TurnOff( activator );
	}

	public override void ChangeTarget( string target )
	{
		base.ChangeTarget( target );
		if ( Npc is ConditionZeroDeletedScenes.CampaignGunship gunship ) gunship.FlightTarget = target;
	}

	internal void ApplyTriggerProperties( Bsp.Entity entity )
	{
		var condition = entity.GetInt( "TriggerCondition", TriggerCondition );
		var target = entity.Has( "TriggerTarget" ) ? entity.GetString( "TriggerTarget" ) : TriggerTarget;
		SetTriggerProperties( condition, target );
	}

	void SetTriggerProperties( int condition, string target )
	{
		TriggerCondition = condition;
		TriggerTarget = target;
		if ( target == "none" ) target = null;
		DamageTarget = condition == 2 ? target : null;
		DeathTarget = condition == 4 ? target : null;
	}

	internal sealed record SavedCampaign( int TriggerCondition, string TriggerTarget,
		ConditionZeroDeletedScenes.CampaignGunship.SavedFlight Flight, string ForcedTarget = null );

	internal SavedCampaign CaptureCampaign() => IsDeletedScenesActor &&
		(TriggerTarget is not null || Npc is ConditionZeroDeletedScenes.CampaignSoldier or ConditionZeroDeletedScenes.CampaignGunship)
		? new( TriggerCondition, TriggerTarget, (Npc as ConditionZeroDeletedScenes.CampaignGunship)?.CaptureFlight(),
			(Npc as ConditionZeroDeletedScenes.CampaignSoldier)?.ForcedTarget ) : null;

	internal void RestoreCampaign( SavedCampaign saved )
	{
		if ( saved is null ) return;
		SetTriggerProperties( saved.TriggerCondition, saved.TriggerTarget );
		if ( Npc is ConditionZeroDeletedScenes.CampaignGunship gunship ) gunship.RestoreFlight( saved.Flight );
		if ( Npc is ConditionZeroDeletedScenes.CampaignSoldier soldier ) soldier.ForcedTarget = saved.ForcedTarget;
	}

	internal void FireDamageTarget()
	{
		if ( TriggerCondition is 13 or 14 && IsDeletedScenesActor )
		{
			FireCampaignTrigger();
			return;
		}
		if ( string.IsNullOrEmpty( DamageTarget ) ) return;
		var target = DamageTarget;
		DamageTarget = null;
		TriggerCondition = 0;
		FireAnimationTarget( target );
	}

	bool IsDeletedScenesActor => Map.IsValid() && !string.IsNullOrEmpty( Map.SequenceSource );

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || TriggerCondition is < 7 or > 14 || !IsDeletedScenesActor ||
			string.IsNullOrEmpty( TriggerTarget ) || TriggerTarget == "none" || Npc is not { Health: > 0 } ||
			Npc.Senses is not { } senses ) return;

		var sound = senses.Disturbance?.Kind;
		var combat = sound is "gunshot" or "explosion" or "combat";
		var seesPlayer = TriggerCondition is 10 or 12 or 13 or 14 && senses.FindNearestVisible( Sandbox.Npcs.Factions.Player ).IsValid();
		var fires = TriggerCondition switch
		{
			7 => sound == "world",
			9 => combat,
			10 or 14 => seesPlayer,
			12 or 13 => seesPlayer || combat,
			_ => false
		};
		if ( fires ) FireCampaignTrigger();
	}

	void FireCampaignTrigger()
	{
		var target = TriggerTarget;
		TriggerCondition = 0;
		if ( target != "none" ) FireAnimationTarget( target );
	}

	internal void FireDeathTarget()
	{
		if ( string.IsNullOrEmpty( DeathTarget ) ) return;
		var target = DeathTarget;
		DeathTarget = null;
		TriggerCondition = 0;
		FireAnimationTarget( target );
	}

	internal void FireAnimationTarget( string name, GameObject activator = null )
	{
		if ( Map.IsValid() ) Fire( Map.BuildOutput( name ), activator ?? GameObject );
	}

	protected override void OnStart()
	{
		if ( !Npc.IsValid() ) Play( IdleSequence );
	}

	/// <summary>
	/// Hold the monster in a named sequence, the way CCineMonster::StartSequence does. A model only
	/// carries the animations its own monster needed, so an unknown name falls back to an idle
	/// rather than leaving it in the bind pose.
	/// </summary>
	public void Play( string sequence )
	{
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() )
			return;

		var names = Renderer.Model.AnimationNames;

		if ( string.IsNullOrEmpty( sequence ) || !names.Contains( sequence ) )
			sequence = Idle( names );

		if ( sequence is null )
			return;

		Renderer.Sequence.Looping = true;
		Renderer.Sequence.Name = sequence;
	}

	/// <summary>
	/// An unscripted GoldSrc monster plays ACT_IDLE. Activities aren't carried through the built
	/// model, so the first idle-labelled sequence stands in - "idle1" on the humanoids, "idle01"
	/// on the G-Man, "idle2" on the forklift.
	/// </summary>
	private static string Idle( IReadOnlyList<string> names )
		=> names.FirstOrDefault( x => x.StartsWith( "idle", StringComparison.OrdinalIgnoreCase ) );
}
