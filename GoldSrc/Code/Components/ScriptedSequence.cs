using Sandbox;

namespace GoldSrc.Maps;

internal interface IScriptedSequenceHandler
{
	bool TryPlay( ScriptedSequence script, GameObject activator );
}

/// <summary>
/// CCineMonster - a scripted_sequence. It takes possession of the monster named by "m_iszEntity"
/// and holds it in an animation, which is how Half-Life poses its opening cast.
/// </summary>
[Category( "GoldSrc" )]
[Icon( "movie" )]
public sealed class ScriptedSequence : MapEntity
{
	[Property] public string IdleSequence { get; set; }
	[Property] public float SearchRadius { get; set; }
	[Property] public bool RemoveOnFinish { get; set; }
	[Property] public int MoveTo { get; set; }
	[Property] public Monster Actor { get; set; }
	[Property] public string ActorName { get; set; }
	[Property, Hide] public bool LeaveCorpse { get; set; }

	/// <summary>"m_iszPlay" - what the monster does once the script is triggered.</summary>
	[Property] public string PlaySequence { get; set; }

	private bool _searching;

	protected override async void OnStart()
	{
		if ( !Networking.IsHost || !string.IsNullOrEmpty( TargetName ) || !string.IsNullOrEmpty( IdleSequence ) ) return;
		await Task.DelaySeconds( 1 );
		if ( CanTrigger ) Trigger();
	}

	internal Monster FindActor()
	{
		if ( string.IsNullOrEmpty( ActorName ) ) return null;
		return Map.FindAll( ActorName ).OfType<Monster>().FirstOrDefault( Available )
			?? Map.Entities.OfType<Monster>().FirstOrDefault( m => Available( m )
				&& (m.SourceClass ?? m.Npc?.ClassName) == ActorName
				&& (!m.Npc.IsValid() || !m.Npc.PerformingScript)
				&& m.WorldPosition.DistanceSquared( WorldPosition ) <= SearchRadius * SearchRadius );
	}

	private static bool Available( Monster m ) => m.IsValid() && !m.GameObject.IsDestroyed
		&& (!m.Npc.IsValid() || m.Npc.Health > 0);

	public override async void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || !Map.IsValid() || _searching ) return;
		if ( !Available( Actor ) )
		{
			_searching = true;
			try
			{
				while ( CanTrigger && Map.IsValid() )
				{
					Actor = FindActor();
					if ( Actor.IsValid() ) break;
					await Task.DelaySeconds( 1 );
				}
			}
			finally
			{
				_searching = false;
			}
			if ( !CanTrigger || !Actor.IsValid() ) return;
		}
		if ( Actor.GetComponent<IScriptedSequenceHandler>()?.TryPlay( this, activator ) == true ) return;
		if ( Actor.Npc.IsValid() )
			Actor.Npc.StartScript( this, activator );
		else
			Actor.Play( PlaySequence );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	internal void Finish( GameObject activator )
	{
		if ( RemoveOnFinish && Map.IsValid() ) RemoveAfter( 0.1f );
		Fire( OnTrigger, activator );
	}
}
