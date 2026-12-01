using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Title( "Deleted Scenes Keyvalue Changer" )]
public sealed class KeyValueChanger : MapEntity
{
	[Property, Hide] public Dictionary<string, string> Values { get; set; } = [];
	[Property] public string NewTarget { get; set; }

	internal sealed record SavedChanges( Dictionary<string, string> Values, string Target );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !Map.IsValid() ) return;

		foreach ( var entity in Map.FindAll( Target ).ToArray() )
		{
			Apply( entity, Values, NewTarget );
			var values = entity.CampaignChanges?.Values ?? new Dictionary<string, string>();
			foreach ( var (key, value) in Values ) values[key] = value;
			entity.CampaignChanges = new( values, NewTarget ?? entity.CampaignChanges?.Target );
		}
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	internal static void Restore( MapEntity entity, SavedChanges saved )
	{
		if ( saved is null ) return;
		Apply( entity, saved.Values, saved.Target );
		entity.CampaignChanges = saved;
	}

	static void Apply( MapEntity entity, Dictionary<string, string> values, string target )
	{
		var changes = new Entity( values );
		switch ( entity )
		{
			case Monster actor: ApplyActorSettings( actor, changes ); break;
			case PathNode node when changes.Has( "wait" ): node.Wait = changes.GetFloat( "wait", node.Wait ); break;
			case TriggerSequence sequence when changes.Has( "sequence_id" ): sequence.SequenceId = changes.GetString( "sequence_id" ); break;
			case ScriptedSequence script when changes.Has( "m_iszEntity" ):
				script.ActorName = changes.GetString( "m_iszEntity" );
				script.Actor = null;
				break;
		}

		if ( target is not null ) entity.ChangeTarget( target );
	}

	static void ApplyActorSettings( Monster actor, Entity changes )
	{
		if ( changes.Has( "TriggerTarget" ) || changes.Has( "TriggerCondition" ) )
			actor.ApplyTriggerProperties( changes );

		switch ( actor.Npc )
		{
			case CampaignSoldier soldier: soldier.ApplyActorSettings( changes ); break;
			case CampaignCivilian civilian: civilian.ApplyActorSettings( changes ); break;
			case CampaignHostage hostage: hostage.ApplyActorSettings( changes ); break;
			case CampaignGunship gunship: gunship.ApplyActorSettings( changes ); break;
			case null when changes.Has( "idleanim" ):
				actor.IdleSequence = changes.GetString( "idleanim" );
				actor.Play( actor.IdleSequence );
				break;
		}
	}
}
