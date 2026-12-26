namespace EvolutionEngine;

/// <summary>A dead enemy. It falls with one of its animations, lies there for a while and disappears.</summary>
[Title( "Warframe Corpse" )]
[Category( "Warframe" )]
public sealed class WarframeCorpse : Component
{
	/// <summary>In seconds.</summary>
	[Property] public float Lifetime { get; set; } = 15;

	/// <summary>Which of the model's death animations to play.</summary>
	[Property, Sync( SyncFlags.FromHost )] public int Death { get; set; }

	/// <summary>Those of the enemy.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string EnemyId { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string AvatarPath { get; set; }

	NpcPresence _presence;
	/// <summary>Someone who joins later only finds the body, and does not see it die.</summary>
	[Sync( SyncFlags.FromHost )] public TimeSince Age { get; set; }
	SkinnedModelRenderer _renderer;

	protected override void OnStart()
	{
		_renderer = GetComponent<SkinnedModelRenderer>();
		_presence = NpcPresence.Create( _renderer, EnemyId, AvatarPath, null );
		if ( Age < 1 ) _presence?.Die();
	}

	protected override void OnUpdate()
	{
		var name = $"death{Death}";
		if ( _renderer.IsValid() && _renderer.Sequence.Name != name )
		{
			// It stays in the last pose when the animation ends.
			_renderer.UseAnimGraph = false;
			_renderer.Sequence.Looping = false;
			_renderer.Sequence.Name = name;
		}
		if ( _renderer.IsValid() ) _presence?.UpdateDead();
		if ( Networking.IsHost && Age > Lifetime ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( _presence is null ) return;
		if ( !Scene.IsLoading && _renderer.IsValid() ) _presence.Vanish();
		_presence.Stop();
	}
}
