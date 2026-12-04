namespace Source1.L4d2;

public sealed class Adrenaline : L4d.SurvivorConsumable
{
	protected override float UseDuration => 1.2f;
	protected override float TemporaryHealthPoints => 25;
	protected override bool NeedsHealing => false;

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		ReloadSounds.Listen( body, this );
	}

	protected override void OnConsumed( GameObject holder )
	{
		var boost = holder.GetComponent<AdrenalineBoost>();
		if ( !boost.IsValid() )
		{
			boost = holder.AddComponent<AdrenalineBoost>();
			holder.Network.Refresh( boost );
		}
		boost.Restart();
	}
}

[Hide]
public sealed class AdrenalineBoost : Component
{
	// Stock survivor movement increases from 210 to 260 while adrenaline is active.
	const float SpeedScale = 260f / 210f;
	[Sync( SyncFlags.FromHost )] TimeUntil Expires { get; set; }
	Vector2? _originalSpeeds;

	internal void Restart() => Expires = 15;

	protected override void OnFixedUpdate()
	{
		if ( Expires <= 0 )
		{
			RestoreSpeeds();
			if ( Networking.IsHost ) Destroy();
			return;
		}
		if ( _originalSpeeds.HasValue || GetComponent<PlayerController>() is not { } player ) return;
		_originalSpeeds = new( player.WalkSpeed, player.RunSpeed );
		player.WalkSpeed *= SpeedScale;
		player.RunSpeed *= SpeedScale;
	}

	void RestoreSpeeds()
	{
		if ( _originalSpeeds is not { } speeds || GetComponent<PlayerController>() is not { } player ) return;
		if ( player.WalkSpeed == speeds.x * SpeedScale ) player.WalkSpeed = speeds.x;
		if ( player.RunSpeed == speeds.y * SpeedScale ) player.RunSpeed = speeds.y;
		_originalSpeeds = null;
	}

	protected override void OnDisabled() => RestoreSpeeds();
}
