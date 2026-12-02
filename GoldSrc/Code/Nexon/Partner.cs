using Sandbox.Npcs;

namespace GoldSrc.Nexon;

internal sealed record PartnerRoster( PartnerProfile[] Partner );
internal sealed record PartnerProfile( string PanelName, string BtnName, int ModelID, int TeamID, float Health, float Speed );

[Title( "Counter-Strike Nexon Partner" )]
public sealed class Partner : Follower
{
	const string Reload = "ref_reload_onehanded";
	SkinnedModelRenderer _weapon;
	bool UsesUsp => Data.HeldModel.EndsWith( "/p_usp.mdl", System.StringComparison.OrdinalIgnoreCase );
	int Capacity => UsesUsp ? 12 : 20;
	[Sync( SyncFlags.FromHost )] int Magazine { get; set; }
	[Sync( SyncFlags.FromHost )] int Reserve { get; set; }

	internal override void OnModelLoaded( ModelLoader loader )
	{
		if ( Networking.IsHost )
		{
			Magazine = Capacity;
			// The default team sidearm comes with two spare magazines.
			Reserve = 2 * Capacity;
		}
	}

	internal override string[] ExtraActions => [Reload];
	internal override float ActionDuration( StudioSequence sequence ) => sequence.Name == Reload
		? (UsesUsp ? 2.7f : 2.2f) : base.ActionDuration( sequence );

	void PrepareWeapon()
	{
		if ( Magazine < Capacity && Reserve > 0 && Find( Reload ) is { } sequence ) PlayAction( sequence );
	}

	internal override void FinishAction( string name )
	{
		if ( name == Reload )
		{
			var rounds = System.Math.Min( Capacity - Magazine, Reserve );
			Magazine += rounds;
			Reserve -= rounds;
		}
		base.FinishAction( name );
	}

	internal override void BeginAttack( GameObject target )
	{
		if ( Magazine > 0 ) base.BeginAttack( target );
		else PrepareWeapon();
	}

	internal override float FollowDistance => 96;

	internal override bool FollowLeader()
	{
		PrepareWeapon();
		const float clearance = 40;
		if ( IsLiveTarget( Leader ) && WorldPosition.DistanceSquared( Leader.WorldPosition ) <= clearance * clearance )
		{
			// Step sideways on the side opposite the owner.
			var left = Rotation.FromYaw( WorldRotation.Yaw() ).Left;
			var side = left.Dot( Leader.WorldPosition - WorldPosition ) >= 0 ? -left : left;
			return MoveToward( WorldPosition + side * clearance, 0, faceTarget: Leader );
		}
		return base.FollowLeader();
	}

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		if ( Magazine <= 0 ) return;
		Magazine--;
		TraceBullet( origin, (end - origin).Normal, Definition.Damage, Definition.Range, tracerFrequency: 0 );
		PlayGunshot( Sounds.Attack, origin );
	}

	internal override void ApplyEquipment()
	{
		if ( _weapon.IsValid() ) return;
		var model = Model.Load( $"mount://csnz/{Data.HeldModel}.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		var gun = new GameObject( Renderer.GameObject, true, "Sidearm" ) { NetworkMode = NetworkMode.Never };
		_weapon = gun.AddComponent<SkinnedModelRenderer>();
		_weapon.Model = model;
		_weapon.BoneMergeTarget = Renderer;
	}

	protected override Relationship GetFallbackRelationship( GameObject other )
	{
		if ( other.GetComponentInParent<Partner>() is { } partner && partner.Data is { } otherData && Data is { } self )
			return new( self.Team == otherData.Team ? Disposition.Friendly : Disposition.Hostile );
		return base.GetFallbackRelationship( other );
	}
}
