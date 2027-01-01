namespace Source1;

[Hide, Alias( "Source1.Portals.ChamberParticles" )]
public sealed class MapParticleSystem : Component, IMapInput
{
	[Property] public string Mount { get; set; } = "portal";
	[Property] public string Effect { get; set; }
	[Property] public string TargetName { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnRunningChanged ) )] public bool Running { get; set; }

	GameObject _effect;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"start" => this.Call( nameof( SetRunning ), new Doo.LiteralExpression { LiteralValue = true } ),
		"stop" or "stopplayendcap" => this.Call( nameof( SetRunning ), new Doo.LiteralExpression { LiteralValue = false } ),
		"stopdestroyimmediately" => this.Call( nameof( DestroyEffect ) ),
		_ => null
	};

	public void SetRunning( bool running )
	{
		if ( running && Running ) Restart();
		else Running = running;
	}

	public void DestroyEffect()
	{
		Clear();
		Running = false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Restart()
	{
		ClearLocal();
		Play();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Clear() => ClearLocal();

	protected override void OnEnabled()
	{
		if ( Running ) Play();
	}

	protected override void OnDisabled() => ClearLocal();

	void OnRunningChanged( bool previous, bool current )
	{
		if ( !Active ) return;
		if ( current ) Play();
		else
		{
			MountedEffects.StopEmission( _effect );
			_effect = null;
		}
	}

	void Play()
	{
		if ( !Active || Application.IsDedicatedServer || _effect.IsValid() ) return;
		var target = string.IsNullOrEmpty( TargetName ) ? null : Scene.Directory.FindByName( TargetName ).FirstOrDefault();
		_effect = MountedEffects.Attach( Effect, GameObject, Mount, target: target );
	}

	void ClearLocal()
	{
		if ( _effect.IsValid() ) _effect.Destroy();
		_effect = null;
	}
}
