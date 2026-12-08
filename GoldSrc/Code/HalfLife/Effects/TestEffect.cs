using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class TestEffect : MapEntity
{
	readonly List<(BeamVisual Beam, float Born)> _beams = [];
	float _start, _next;
	bool _active;
	EffectSprite _texture;
	System.Random _random;

	public override void Trigger( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost ) StartBurst( Game.Random.Int( 0, int.MaxValue - 1 ) );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void StartBurst( int seed )
	{
		if ( Application.IsDedicatedServer ) return;
		_random = new( seed );
		_start = Time.Now;
		_next = _start + 0.1f;
		_active = true;
	}

	protected override void OnUpdate()
	{
		if ( !_active || Time.Now < _next ) return;
		if ( Time.Now >= _start + 3 )
		{
			foreach ( var (beam, _) in _beams )
				if ( beam.IsValid() ) beam.GameObject.Destroy();
			_beams.Clear();
			_active = false;
			return;
		}

		while ( _beams.Count < 24 && _next <= Time.Now )
		{
			AddBeam( _next );
			_next += 0.1f;
		}
		if ( _beams.Count == 24 ) _next = Time.Now + 0.1f;
		Color tint = new Color32( 255, 180, 100 );
		foreach ( var (beam, born) in _beams )
			if ( beam.IsValid() ) beam.Color = tint.WithAlpha( (Time.Now - born) / (_start + 3 - born) );
	}

	void AddBeam( float born )
	{
		float Axis() => (float)_random.NextDouble() * 2 - 1;
		var direction = new Vector3( Axis(), Axis(), Axis() ).Normal;
		var end = Scene.Trace.Ray( WorldPosition, WorldPosition + direction * 128 )
			.WithoutTags( "npc", "player", "playercontroller", "trigger" ).Run().EndPosition;
		if ( _texture is null && Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount && mount.GetIndexedSprite( "lgtning" ) is { } sprite )
			_texture = new() { Frames = [new() { Sprite = sprite }] };
		var go = new GameObject( GameObject, false, "Lightning beam" );
		go.NetworkMode = NetworkMode.Never;
		var beam = go.AddComponent<BeamVisual>();
		beam.StartPosition = WorldPosition;
		beam.EndPosition = end;
		beam.Width = 10;
		beam.ScrollRate = 1.2f;
		beam.Texture = _texture;
		_beams.Add( (beam, born) );
		go.Enabled = true;
	}
}
