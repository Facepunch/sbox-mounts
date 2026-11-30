namespace Source1.Css;

public sealed class GrenadeWeapon : ProjectileWeapon
{
	internal static readonly string[] ThrowSequences = ["Idle_Shoot_GREN1", "Idle_Shoot_GREN2"];
	[Sync( SyncFlags.FromHost )] internal TimeSince? NpcThrowAge { get; private set; }

	[Sync( SyncFlags.FromHost )] internal bool NpcReleased { get; private set; }

	protected override bool CanReleaseNpcThrow()
	{
		if ( Holder is not Bot bot ) return true;
		if ( NpcThrowAge >= 2f )
		{
			Inventory?.SwitchToBest();
			return false;
		}
		if ( FriendAhead( bot ) ) return false;
		NpcReleased = true;
		NpcThrowAge = 0;
		return true;
	}

	static bool FriendAhead( Bot bot )
	{
		bool BlocksThrow( Component actor )
		{
			var friend = actor.GameObject;
			if ( friend == bot.GameObject || bot.GetDisposition( friend ) != Sandbox.Npcs.Disposition.Friendly || !Sandbox.Npcs.BaseNpc.IsLiveTarget( friend ) ) return false;
			var eye = Sandbox.Npcs.BaseNpc.CalculateEyePosition( friend );
			if ( bot.WorldRotation.Forward.Dot( (eye - bot.EyePosition).Normal ) <= 0.95f ) return false;
			var hit = bot.Scene.Trace.Ray( bot.EyePosition, eye ).IgnoreGameObjectHierarchy( bot.GameObject ).WithoutTags( "trigger" ).Run();
			return !hit.Hit || hit.GameObject == friend || friend.IsDescendant( hit.GameObject );
		}

		return bot.Scene.GetAllComponents<Bot>().Any( BlocksThrow ) || bot.Scene.GetAllComponents<PlayerController>().Any( BlocksThrow );
	}

	protected override float ThrowWindup( float duration )
	{
		if ( Holder is not Bot bot ) return duration;
		NpcThrowAge = 0;
		return bot.Renderer.Model.AnimationClips().TryGetValue( ThrowSequences[0], out var prime ) ? prime.Duration : duration;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost )
		{
			NpcThrowAge = null;
			NpcReleased = false;
		}
		base.OnHolstered();
	}

	public override Ray AimRay => Holder is Bot bot && bot.ActiveSchedule is Sandbox.Npcs.Schedules.CombatEngageSchedule { Target: { } target } && target.IsValid()
		? new Ray( bot.EyePosition, (target.WorldPosition - bot.EyePosition).Normal ) : base.AimRay;

	public override Transform GetMuzzleTransform() => Holder is Bot bot ? new( bot.EyePosition, bot.WorldRotation ) : base.GetMuzzleTransform();

	internal override WeaponClips ConfigureThrow( Model model, WeaponClips clips ) => clips with
	{
		ThrowWindup = ModelSequences.Of( model ).FindActivity( "ACT_VM_PULLPIN", clips.ThrowWindup ),
		WindupDuration = 0,
		PrimaryThrow = clips.PrimaryThrow with { Delay = 0.1f }
	};

	protected override void OnRedraw()
	{
		if ( !Inventory.IsValid() || !IsActive ) return;
		if ( Holder is Bot || !HasPrimaryAmmo() ) Inventory.Remove( this );
		else Inventory.SwitchToBest();
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		var (direction, speed) = Grenade.ThrowDirection( forward );
		if ( Holder is Bot bot ) inherited = bot.Animation.MoveVelocity;
		return (CheckThrowPosition( eye, eye + direction * 16, Grenade.HullSize ), inherited + direction * speed);
	}
}
