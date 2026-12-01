namespace GoldSrc.Nexon;

public sealed class Kraken : StudioMonster
{
	static readonly string[] TentacleIdles = ["idleA", "idleB", "idleC"];
	BoxCollider _hull;
	ModelHitboxes _hitboxes;
	readonly HashSet<PlayerController> _contactHits = [];
	int _contactSerial = -1;
	bool _contactsFinished;
	TimeUntil _idleDelay;
	bool IsTentacle => base.RestSequence?.Name == "idleA";
	[Sync( SyncFlags.FromHost )] int IdleChoice { get; set; }

	internal override string[] ExtraActions => IsTentacle ? ["appear", "smashL", "smashR", "swingL", "swingR", .. TentacleIdles] : ["appear"];
	internal override StudioSequence RestSequence => IsTentacle ? Find( TentacleIdles[IdleChoice] ) : base.RestSequence;

	internal override void FinishAction( string name )
	{
		if ( IsTentacle && (name == "appear" || IsContactAttack( name )) )
		{
			IdleChoice = Game.Random.Int( 0, TentacleIdles.Length - 1 );
			_idleDelay = Game.Random.Float( 0, 3 );
		}
	}

	internal override void IdleMovement()
	{
		if ( IsTentacle ) TrySideAttack();
		else base.IdleMovement();
	}

	internal override bool TryMovingAttack( GameObject target, Vector3 aim ) => TrySideAttack();

	bool TrySideAttack()
	{
		if ( !IsTentacle || _idleDelay > 0 ) return false;
		// The standalone tentacle (31103) uses the right-hand sequences.
		PlayAction( Find( Game.Random.Int( 1, 10 ) < 5 ? "smashR" : "swingR" ) );
		return true;
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		_hull = GetComponentInChildren<BoxCollider>();
		_hitboxes = GetComponentInChildren<ModelHitboxes>();
	}

	internal override void PlaceAtSpawn() => PlayAction( Find( "appear" ) );

	static bool IsContactAttack( string name ) => name is "smash" or "smashL" or "smashR" or "swingL" or "swingR";

	internal override float[] StrikeTimes( StudioSequence attack ) => IsContactAttack( attack.Name ) ? [] : base.StrikeTimes( attack );

	void CheckContacts()
	{
		if ( ActionSerial != _contactSerial )
		{
			_contactSerial = ActionSerial;
			_contactHits.Clear();
			_contactsFinished = false;
		}
		if ( _contactsFinished ) return;
		// Only the straight smash stops testing at its impact frame.
		_contactsFinished = Action == "smash" && ActionTime >= Find( "smash" ).Duration * (98f / 256);
		if ( Renderer.GetAttachment( "attachment2" ) is not { } root || Renderer.GetAttachment( "attachment4" ) is not { } tip ) return;
		var axis = tip.Position - root.Position;
		var lengthSquared = axis.LengthSquared;
		if ( lengthSquared <= 0 ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( _contactHits.Contains( player ) || !IsLiveTarget( player.GameObject ) ) continue;
			var center = player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.5f;
			var offset = center - root.Position;
			var fraction = offset.Dot( axis ) / lengthSquared;
			if ( fraction < 0 || fraction > 1 || (offset - axis * fraction).LengthSquared > 150 * 150 ) continue;
			_contactHits.Add( player );
			PunchPlayer( player, ContactVelocity( center ), Angles.Zero, replaceVelocity: true );
			var hit = new DamageInfo { Attacker = GameObject, Weapon = GameObject, Origin = root.Position, Position = center, Damage = Definition.Damage };
			hit.Tags.Add( "club" );
			player.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( hit );
		}
	}

	Vector3 ContactVelocity( Vector3 center )
	{
		// The nearest attachment in the horizontal plane determines the direction of the launch.
		var nearest = Vector3.Zero;
		var distance = float.PositiveInfinity;
		for ( var i = 1; i <= 6; i++ )
		{
			if ( Renderer.GetAttachment( $"attachment{i}" ) is not { } joint ) continue;
			var offset = (center - joint.Position).WithZ( 0 );
			if ( offset.LengthSquared >= distance ) continue;
			distance = offset.LengthSquared;
			nearest = offset;
		}
		return Action is "swingL" or "swingR"
			? nearest.Normal * 600 + Vector3.Up * 600
			: nearest.Normal * 100 + Vector3.Up * 700;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 && IsTentacle && IsContactAttack( Action ) ) CheckContacts();

		// Both parts become solid when they finish emerging. The action also replicates to late joiners.
		var solid = Action != "appear";
		if ( _hull.IsValid() && _hull.Enabled != solid )
		{
			_hull.Enabled = solid;
			_hitboxes.Enabled = solid;
		}
	}
}
