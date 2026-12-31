namespace IWEngine.CallOfDuty2;

/// <summary>A block of the level that does something to those in it, however it's cut.</summary>
public sealed class AreaBlock( BBox around, Plane[] sides )
{
	public BBox Around { get; } = around;

	/// <summary>A round one. The game counts from a little below its floor.</summary>
	public static AreaBlock Round( Vector3 at, float radius, float height ) => new( new BBox( at - new Vector3( radius, radius, 16 ), at + new Vector3( radius, radius, height ) ),
		Enumerable.Range( 0, 12 ).Select( x => Rotation.FromYaw( x * 30 ).Forward ).Select( x => new Plane( x, Vector3.Dot( x, at ) + radius ) ).ToArray() );

	/// <summary>Boxes that fill it, more or less.</summary>
	public IEnumerable<BBox> Boxes()
	{
		if ( sides.Length == 0 )
		{
			yield return Around;
			yield break;
		}
		const int most = 24;
		float width = MathF.Max( 48, Around.Size.y / most ), step = MathF.Max( 16, Around.Size.x / 64 ), height = Around.Center.z;
		for ( float y = Around.Mins.y; y < Around.Maxs.y; y += width )
		{
			float? low = null, high = null;
			for ( float x = Around.Mins.x + step / 2; x < Around.Maxs.x; x += step )
				if ( Holds( new Vector3( x, MathF.Min( y + width / 2, Around.Maxs.y ), height ) ) ) (low, high) = (low ?? x - step / 2, x + step / 2);
			if ( low is { } from && high is { } to ) yield return new BBox( new Vector3( from, y, Around.Mins.z ), new Vector3( to, MathF.Min( y + width, Around.Maxs.y ), Around.Maxs.z ) );
		}
	}

	/// <summary>Whether a place is behind all of the block's sides.</summary>
	public bool Holds( Vector3 at ) => Around.Contains( at ) && sides.All( x => x.GetDistance( at ) <= 0 );
}

/// <summary>Kills whoever gets there, such as those who fall off the ship. Minefields click first, which leaves a moment to run.</summary>
[Hide]
public sealed class DeadlyArea : Component
{
	const float Damage = 1000, Often = 0.1f, MineDelay = 0.75f, MineRadius = 300, MineMost = 2000, MineLeast = 50, Above = 8;
	const string MineEffect = "fx/explosions/grenadeExp_dirt.efx", Click = "minefield_click", Bang = "explo_mine";

	internal AreaBlock[] Blocks { get; set; } = [];
	/// <summary>Whether mines are what kills here.</summary>
	[Property] public bool Mines { get; set; }

	readonly Dictionary<Component, TimeUntil> _steppedOn = [];
	TimeUntil _next;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	bool Holds( Component body ) => Blocks.Any( x => x.Holds( body.WorldPosition + Vector3.Up * Above ) );

	// Everyone sees and hears this by themselves, but only the host hurts anyone
	protected override void OnFixedUpdate()
	{
		if ( !_next ) return;
		_next = Often;
		if ( Mines ) BlowUp();
		if ( !Mines && !Networking.IsHost ) return;
		foreach ( var body in Scene.GetAllComponents<IDamageable>().OfType<Component>().Where( x => x.IsValid() && Holds( x ) ).ToArray() )
		{
			if ( !Mines )
			{
				(body as IDamageable).OnDamage( new DamageInfo { Damage = Damage, Position = body.WorldPosition, Origin = body.WorldPosition } );
				continue;
			}
			// One body can have several parts that can be hurt
			if ( !(body.GetComponentInParent<PlayerController>().IsValid() || body.GetComponent<EnemySoldier>().IsValid()) || _steppedOn.Keys.Any( x => x.GameObject.Root == body.GameObject.Root ) ) continue;
			_steppedOn[body] = MineDelay;
			Sounds?.Play( Click, body.GameObject );
		}
	}

	void BlowUp()
	{
		foreach ( var gone in _steppedOn.Keys.Where( x => !x.IsValid() ).ToArray() ) _steppedOn.Remove( gone );
		foreach ( var body in _steppedOn.Where( x => x.Value ).Select( x => x.Key ).ToArray() )
		{
			_steppedOn.Remove( body );
			if ( !Holds( body ) ) continue;
			var at = body.WorldPosition;
			Effects.Play( Scene, MineEffect, at, Vector3.Up );
			Sounds?.PlayAt( Bang, at );
			if ( Networking.IsHost ) Blasts.Hurt( MineRadius, MineMost, MineLeast, at + Vector3.Up, GameObject, null, null, MineMost );
		}
	}
}
