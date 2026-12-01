using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Alien Grunt" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_alien_grunt", "agrunt", MonsterClass.AlienMilitary, 90, 32, 64, 125, Mount = "bhl",
	ArmorGroup = 10, Attack = NpcAttack.Projectile, Damage = 5, Range = 1024, ProjectileModel = "hornet",
	Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class BrutalAlienGrunt : AlienGrunt
{
	enum FoodChunk { None, Human, Alien }

	[Sync( SyncFlags.FromHost ), Change( nameof( FoodChanged ) )] int FoodInMouthValue { get; set; }
	FoodChunk FoodInMouth
	{
		get => (FoodChunk)FoodInMouthValue;
		set => FoodInMouthValue = (int)value;
	}

	internal override void ApplyMapProperties( Bsp.Entity entity ) => Gagged = (entity.SpawnFlags & 2) != 0;

	internal override void ApplyEquipment()
	{
		base.ApplyEquipment();
		Renderer.SetBodyGroup( "food", (int)FoodInMouth );
	}

	void FoodChanged( int before, int after )
	{
		if ( Renderer?.Model.IsValid() == true ) Renderer.SetBodyGroup( "food", after );
	}

	internal override void HandleActionEvent( int id )
	{
		switch ( id )
		{
			case 16: BiteCorpse(); break;
			case 17: Swallow(); break;
			default: base.HandleActionEvent( id ); break;
		}
	}

	void BiteCorpse()
	{
		if ( !Networking.IsHost || FoodInMouth != FoodChunk.None || !Renderer.TryGetBoneTransform( "Bone09", out var mouth ) ) return;
		var point = mouth.Position - WorldRotation.Up * 15;
		var bite = Scene.Trace.Sphere( 5, point, point ).WithTag( "ragdoll" ).UseHitboxes().Run();
		var corpse = bite.GameObject?.GetComponentInParent<CorpseDamage>();
		if ( !corpse.IsValid() || corpse.Blood == BloodColor.None ) return;
		FoodInMouth = corpse.Human ? FoodChunk.Human : FoodChunk.Alien;

		if ( corpse.Renderer.Model?.ResourcePath?.StartsWith( "mount://bhl/", System.StringComparison.OrdinalIgnoreCase ) == true )
		{
			var tags = bite.Hitbox?.Tags;
			var (group, variant) = tags switch
			{
				_ when tags?.Has( "hitgroup_1" ) == true => ("head", 3),
				_ when tags?.Has( "hitgroup_4" ) == true => ("leftarm", 3),
				_ when tags?.Has( "hitgroup_5" ) == true => ("rightarm", 3),
				_ when tags?.Has( "hitgroup_6" ) == true => ("leftleg", 3),
				_ when tags?.Has( "hitgroup_7" ) == true => ("rightleg", 3),
				_ => ("torso", 2)
			};
			if ( corpse.Renderer.Model.Parts.All.Any( part => part.Name == group && part.Choices.Count > variant ) )
				SetCorpsePart( corpse, group, variant );
		}
		EmitSound( "common/amputation_light.wav", point );
		BloodEffects.Spray( corpse.Blood, point, 30, Definition.Mount );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SetCorpsePart( CorpseDamage corpse, string group, int variant )
	{
		if ( !corpse.IsValid() || !corpse.Renderer.IsValid() ) return;
		corpse.Renderer.SetBodyGroup( group, variant );
		if ( group == "head" && variant == 3 && corpse.GetComponent<BrutalPosedCorpse>().IsValid() ) corpse.HasHeadGib = false;
		if ( corpse.GetComponent<NpcCorpse>() is { } animated ) animated.BodyGroups = corpse.Renderer.BodyGroups;
	}

	void Swallow()
	{
		if ( !Networking.IsHost || FoodInMouth == FoodChunk.None ) return;
		var blood = FoodInMouth == FoodChunk.Human ? BloodColor.Red : BloodColor.Yellow;
		FoodInMouth = FoodChunk.None;
		if ( !Renderer.TryGetBoneTransform( "Bone04", out var first ) || !Renderer.TryGetBoneTransform( "Bone01", out var second ) ) return;
		var point = (first.Position + second.Position) * 0.5f;
		EmitSound( "common/gibsplat.wav", point );
		BloodEffects.Stream( (int)blood, point, Vector3.Random.Normal, Game.Random.Int( 0, 30 ), Definition.Mount );
	}
}
