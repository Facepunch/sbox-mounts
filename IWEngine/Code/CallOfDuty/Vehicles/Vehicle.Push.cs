using Sandbox.Npcs;

namespace IWEngine.CallOfDuty;

// Nobody gets underneath: whoever stands where a vehicle goes is pushed aside. Every computer does that for its own player
public sealed partial class Vehicle
{
	const float PersonWide = 15, PushSpeed = 260, OnTop = 36;

	/// <summary>Move someone out of its way.</summary>
	internal void PushAside( GameObject person )
	{
		if ( IsWreck || Kind is not { IsFixed: false } kind || !person.IsValid() || SeatOf( person ).IsValid() ) return;
		var at = WorldTransform.PointToLocal( person.WorldPosition );
		float front = kind.File.Front + PersonWide, back = kind.File.Back + PersonWide, side = (kind.IsTank ? 60 : 37) + PersonWide;
		if ( at.z is < -70 or > OnTop || at.x > front || at.x < -back || MathF.Abs( at.y ) > side ) return;
		// The shortest way out that has no wall in it
		var ways = new (Vector3 Way, float Far)[] { (Vector3.Forward, front - at.x), (Vector3.Backward, at.x + back), (Vector3.Left, side - at.y), (Vector3.Right, at.y + side) };
		foreach ( var (way, far) in ways.OrderBy( x => x.Far ) )
		{
			var outward = (WorldRotation * way).WithZ( 0 ).Normal;
			var chest = person.WorldPosition + Vector3.Up * 40;
			if ( Scene.Trace.Ray( chest, chest + outward * (far + PersonWide) ).Radius( 6 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( person ).WithoutTags( "trigger", "player", "npc", "playercontroller", "projectile" ).Run().Hit ) continue;
			person.WorldPosition += outward * MathF.Min( far, (PushSpeed + MathF.Abs( Speed )) * Time.Delta );
			if ( person.GetComponent<PlayerController>() is { Body: { IsValid: true } body } && Vector3.Dot( body.Velocity, outward ) is < 0 and var into ) body.Velocity -= outward * into;
			return;
		}
	}

	/// <summary>Those who aren't players are moved by the host.</summary>
	void PushNpcs()
	{
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() ) if ( npc.WorldPosition.Distance( WorldPosition ) < 300 ) PushAside( npc.GameObject );
	}

	/// <summary>Whether driving over someone does nothing, as they're on the driver's side.</summary>
	bool Spares( GameObject person ) => Match.IsRunning && !Match.FriendlyFire && Driver.IsValid() && Match.Current.AreEnemies( Match.FighterOf( Driver ), person ) == false;
}
