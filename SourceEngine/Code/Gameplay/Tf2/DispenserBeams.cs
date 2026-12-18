using System;

namespace Source1.Tf2;

/// <summary>
/// TF2's dispenser_heal_red/blue beams from the dispenser's heal_origin to each friendly player it is serving. Every
/// client works out the targets itself with the same range and sight test the host heals with, so nothing extra is
/// networked. Drawn on every client.
/// </summary>
internal sealed class DispenserBeams : IDisposable
{
	readonly Dictionary<PlayerController, (GameObject Effect, GameObject Target)> _beams = new();
	TimeUntil _nextCheck;

	/// <summary>Starts beams to new targets and ends beams to players who left range. <paramref name="targets"/> is only called a few times a second.</summary>
	public void Update( SkinnedModelRenderer renderer, bool active, bool blue, Func<IEnumerable<PlayerController>> targets )
	{
		if ( !active || !renderer.IsValid() || !renderer.Enabled )
		{
			Clear();
			return;
		}
		if ( _nextCheck <= 0 )
		{
			_nextCheck = 0.2f;
			var wanted = targets().ToHashSet();
			foreach ( var gone in _beams.Keys.Where( x => !wanted.Contains( x ) ).ToList() ) End( gone );
			var origin = renderer.GetAttachmentObject( "heal_origin" );
			if ( origin.IsValid() )
				foreach ( var player in wanted.Where( x => !_beams.ContainsKey( x ) ) ) Start( origin, player, blue );
		}
		foreach ( var (player, beam) in _beams )
			if ( player.IsValid() && beam.Target.IsValid() ) beam.Target.WorldPosition = TargetPoint( player );
	}

	void Start( GameObject origin, PlayerController player, bool blue )
	{
		var effect = MountedEffects.Attach( blue ? "dispenser_heal_blue" : "dispenser_heal_red", origin, "tf2" );
		if ( !effect.IsValid() ) return;
		var target = new GameObject( false, "Dispenser beam target" ) { NetworkMode = NetworkMode.Never, WorldPosition = TargetPoint( player ) };
		target.Enabled = true;
		MountedEffects.SetPathEnds( effect, origin, target );
		foreach ( var child in effect.Children.ToList() )
		{
			// The patient glow is emitted at and locked to control point 1, the player. The converter put it on control point 0.
			if ( child.Name.EndsWith( "_healing", StringComparison.Ordinal ) )
			{
				child.SetParent( target, false );
				child.LocalPosition = Vector3.Zero;
			}
		}
		_beams[player] = (effect, target);
	}

	/// <summary>Where the beam ends: TF2 puts control point 1 50 units above the player's origin.</summary>
	static Vector3 TargetPoint( PlayerController player ) => player.WorldPosition + Vector3.Up * 50;

	void End( PlayerController player )
	{
		if ( !_beams.Remove( player, out var beam ) ) return;
		beam.Effect?.Destroy();
		beam.Target?.Destroy();
	}

	public void Clear()
	{
		foreach ( var player in _beams.Keys.ToList() ) End( player );
	}

	public void Dispose() => Clear();
}
