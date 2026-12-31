namespace Source1;

/// <summary>Applies the mounted model's damage modifiers before the prop loses health.</summary>
public sealed class PropDamage : Component, IMapOutputs
{
	void IMapOutputs.Wire( System.Func<string, bool, Doo> output )
	{
		OnBreak = output( "OnBreak", true );
		OnTakeDamage = output( "OnTakeDamage", true );
	}

	[Property] public ActivatorFilter Filter { get; set; }
	[Property] public Doo OnTakeDamage { get; set; }
	[Property] public Doo OnBreak { get; set; }
	Prop _prop;
	[Sync] TimeUntil BurningUntil { get; set; }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void ApplyImpulseAt( GameObject target, Vector3 origin, Vector3 impulse )
	{
		if ( target.IsValid() && target.GetComponent<Rigidbody>() is { IsProxy: false, MotionEnabled: true } body )
			body.ApplyImpulseAt( origin, impulse );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void ApplyHit( GameObject target, GameObject attacker, GameObject weapon, Vector3 origin, Vector3 position, Vector3 impulse, float damage, string[] tags )
	{
		if ( !target.IsValid() || target.IsProxy ) return;
		if ( impulse != Vector3.Zero && target.GetComponent<Rigidbody>() is { MotionEnabled: true } body )
			body.ApplyImpulseAt( origin, impulse );
		var hit = new DamageInfo( damage, attacker, weapon ) { Origin = origin, Position = position, Impulse = impulse };
		foreach ( var tag in tags ) hit.Tags.Add( tag );
		target.GetComponentInParent<Component.IDamageable>()?.OnDamage( hit );
	}

	internal static void Attach( Prop prop )
	{
		if ( prop.GetComponent<PropDamage>().IsValid() || prop.Model?.GetData<PropDamageModifiers>() is null ) return;
		var component = prop.GameObject.AddComponent<PropDamage>();
		if ( Networking.IsHost ) prop.Network.Refresh( component );
	}

	protected override void OnEnabled()
	{
		_prop = GetComponent<Prop>();
		if ( !_prop.IsValid() ) return;
		_prop.OnPropTakeDamage += OnDamage;
		if ( OnBreak is not null ) _prop.OnPropBreak += BreakOutput;
	}

	protected override void OnDisabled()
	{
		if ( !_prop.IsValid() ) return;
		_prop.OnPropTakeDamage -= OnDamage;
		_prop.OnPropBreak -= BreakOutput;
	}

	[Rpc.Host]
	void BreakOutput() => RunDoo( OnBreak, c => c.SetArgument( "user", _prop.LastAttacker ) );

	void OnDamage( DamageInfo hit )
	{
		if ( Filter.IsValid() && !Filter.AcceptsDamage( hit ) )
		{
			hit.Damage = 0;
			return;
		}
		ApplyModifiers( hit );
		if ( OnTakeDamage is not null && hit.Damage > 0 )
			DamageOutput( hit.Attacker );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void DamageOutput( GameObject attacker ) => RunDoo( OnTakeDamage, c => c.SetArgument( "user", attacker ) );

	void ApplyModifiers( DamageInfo hit )
	{
		var bullet = hit.Tags.Has( DamageTags.Bullet );
		var blast = hit.Tags.Has( DamageTags.Explosion );
		if ( !(bullet || blast) || _prop.Model?.GetData<PropDamageModifiers>() is not { } modifiers ) return;

		var projectile = blast && hit.Weapon.IsValid() ? hit.Weapon.GetComponent<Projectile>() : null;
		var scale = bullet ? modifiers.Bullet * (hit.Tags.Has( "buckshot" ) ? 2 : 1) : 1;
		if ( blast && projectile is null or { Blast: Projectile.BlastMode.PropFalloff } )
		{
			scale *= modifiers.Explosive;

			if ( projectile is { Radius: > 0, Blast: Projectile.BlastMode.PropFalloff } )
			{
				var bounds = _prop.Model.PhysicsBounds.Transform( WorldTransform );
				var testZ = projectile.UnderwaterBlast ? bounds.Mins.z : bounds.Maxs.z;
				if ( SourceWaterMap.IsUnderwater( Scene, bounds.Center.WithZ( testZ ) ) != projectile.UnderwaterBlast )
				{
					hit.Damage = 0;
					return;
				}

				// The blast trace already found the exposed surface of this prop.
				if ( GameObject == GameObject.Root )
				{
					var fraction = hit.Origin.Distance( hit.Position ) / projectile.Radius;
					hit.Damage = projectile.Damage * (1 - fraction.Clamp( 0, 1 ));
				}
			}
		}
		hit.Damage = System.MathF.Truncate( hit.Damage * scale );
		if ( hit.Damage <= 0 ) return;
		if ( blast && modifiers.ResistLethalBlast && hit.Damage >= _prop.Health && hit.Weapon.IsValid() )
		{
			var distance = _prop.Model.PhysicsBounds.Transform( WorldTransform ).Center.Distance( hit.Origin );
			var seconds = distance < 32 ? Game.Random.Float( 0.1f, 0.2f )
				: (5 * distance / 256).Clamp( 0.5f, 5 ) + Game.Random.Float( 0, 0.5f );
			hit.Damage = _prop.Health - System.MathF.Min( _prop.Health, 5 * seconds );
		}
		if ( hit.Damage >= _prop.Health ) return;
		if ( bullet && modifiers.IgniteAtHalfHealth )
		{
			if ( BurningUntil > 0 ) hit.Damage = _prop.Health;
			else if ( _prop.Health - hit.Damage <= _prop.Model.Data.Health / 2 )
			{
				_prop.Health = _prop.Model.Data.Health;
				StartBurning();
			}
		}
		else if ( blast && !modifiers.FireResistant && (modifiers.ResistLethalBlast || projectile?.IgnitesPropsOnBlast == true) )
			StartBurning();
	}

	void StartBurning()
	{
		if ( BurningUntil > 0 ) return;
		var lifetime = Game.Random.Float( 10, 15 );
		BurningUntil = lifetime;
		Ignite( lifetime );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Ignite( float lifetime ) => PropFire.Ignite( _prop, lifetime.Clamp( 10, 15 ) );
}
