using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using Toast;

namespace TheNextFrontier
{
	public enum CargoState
    {
        None,
        UnloadingCargo,
        UnloadedCargo,
        LoadingCargo
    }
	
    public class StarshipLanding : Entity
    {   	
 		private enum LandingState
        {
            ReentryInterface,   // Future: transitioning from orbital speed to subsonic regime
            BellyFlopFreeFall,  // Belly-flop descent, engines off, monitoring for flip trigger
            FlipPrepare,        // Gimbal engines to flip angle before ignition
            FlipInitiate,       // Engines on, gimbal offset, rotating toward vertical
            FlipArrest,         // PD controller arresting rotation near vertical
            LandingBurn,        // Vertical, decelerating to touchdown
            TerminalDescent,    // Last stretch on one engine, upright, slow descent to touchdown
            Landed              // Touchdown — engines off
        }

        // --- Altitude sources (all states) ---
        public float LaserAcquireAltitude = 45000.0f;
        public float LaserLockAltitude = 35000.0f;

        // --- Flip trigger (BellyFlopFreeFall) ---
        public float FlipSequenceTime = 5.98f;
        public float FlipSequenceSpeedLoss = 120.0f;
        public float FlipSequenceAltitudeOffset = 292.0f;
        public float LandingBurnPlanThrottle = 0.5f;
        public float SafetyMarginMeters = 300.0f;    // Extra altitude buffer above computed minimum

        // --- Flip (FlipPrepare, FlipInitiate) ---
        public float FlipGimbalAngleDeg = -15.0f;    // Gimbal to initiate flip (negative = toward heat shield)
        public float FlipThrottle = 0.5f;            // Throttle during flip
        public float PitchVerticalThresh = 8.0f;     // Degrees from vertical to transition out of flip

        // --- Arrest (FlipArrest) ---
        public float ArrestThrottle = 0.1f;
        public float MinArrestThrottle = 0.1f;
        public float AngVelDeadband = 2.0f;          // deg/s — "rotation stopped" threshold
        public float DriftKillSpeed = 1.0f;

        // --- Attitude control (FlipArrest, LandingBurn, TerminalDescent) ---
        public float ArrestKp = 0.4f;                // Proportional gain: gimbal per degree of pitch error
        public float ArrestKd = 0.8f;                // Derivative gain: gimbal per deg/s of angular velocity
        public float MaxArrestGimbal = 15.0f;        // Max gimbal magnitude during arrest (degrees)
        public float AttitudeReferenceThrust = 1650000.0f;
        public float MaxAttitudeGainScale = 6.0f;

        // --- Landing burn (LandingBurn) ---
        public float LateralTiltGain = 1.0f;
        public float MaxLateralTilt = 10.0f;
        public float LateralTiltFadeStartAltitude = 150.0f;
        public float LegDeployAltitude = 500.0f;

        // --- Terminal descent (TerminalDescent) ---
        public float TerminalDescentAltitude = 50.0f;
        public float TerminalDescentSpeed = 5.0f;
        public float TerminalDescentGain = 1.0f;
        public int TerminalDescentEngineCount = 1;
        public float TerminalTiltGain = 4.0f;
        public float TerminalMaxTilt = 3.0f;
        public float TerminalTiltFadeAltitude = 15.0f;
        public float TerminalUprightAltitude = 5.0f;
        public float TargetTouchdownSpeed = 2.0f;    // m/s at ground contact

        // --- Engines (all powered states) ---
        public float MaxThrustNewtons = 2200000.0f;  // Single Raptor-class engine
        public int ActiveEngineCount = 3;            // Engines lit at ignition and in the landing burn

        // --- Engine effects: ignition ramp, sound, ground dust ---
        public float IgnitionRampTime = 0.5f;
        public float IgnitionLifeTimeStart = 0.01f;
        public float IgnitionIntensityStart = 0.5f;
        public float IgnitionSpawnDelayMult = 4.0f;
        public float RaptorSoundMinVolume = 0.4f;
        public float RaptorSoundMinPitch = 0.9f;
        public float RaptorSoundMaxPitch = 1.1f;
        public float RaptorSoundResponse = 0.15f;
        public float DustPlumeReachMargin = 1.4f;
        public float DustSpawnDelayFar = 0.0f;
        public float DustSpawnDelayNear = 0.0f;
        public float DustOutwardFar = 0.0f;
        public float DustOutwardNear = 0.0f;
        public float DustUpwardFar = 0.0f;
        public float DustUpwardNear = 0.0f;

        // --- Vents (BellyFlopFreeFall through Landed) ---
        public float CommonDomeVentPostLandingTime = 30.0f;
        public float HeaderVentDuration = 60.0f;

        // --- Cargo (Landed) ---
        public float RampApproachDistance = 3.0f;
        public float SlopeDistance = 5.0f;
        public float ClearDistance = 3.0f;
        public float SlopeAngle = 20.0f;
        public float CargoTranslationSpeed = 1.0f;
        public float CargoRotationSpeed = 30.0f;

        private float mLandedTime = -1f;                      // -1 = hasn't landed yet

        private Entity mDustKickupEntity;
        private ParticlesComponent mDustParticles;
        private TransformComponent mDustTransform;

        // Authored "full throttle" values, captured once so the ramp has a target.
        private float mFullLifeTime;
        private float mFullSpawnDelay;
        private float mFullStartIntensity;
        private float mIgnitionTime = -1f;          // -1 = engines have never fired

		private AudioComponent mRaptorSound;
		private float mRaptorSoundLevel = 0f;

        private TransformComponent mShipTransform;
        private RigidBodyComponent mRigidBody;
        private BoxColliderComponent mBoxCollider;
        private MeshComponent mMesh;

        private Entity mStarship;
        private Entity mRS1;
        private Entity mRS2;
        private Entity mRS3;

        private TransformComponent mRaptorSea1TC;
        private TransformComponent mRaptorSea2TC;
        private TransformComponent mRaptorSea3TC;

        private ParticlesComponent mRS1Particles;
        private ParticlesComponent mRS2Particles;
        private ParticlesComponent mRS3Particles;
        private ParticlesComponent mAftVent1;
        private ParticlesComponent mAftVent2;
        private ParticlesComponent mCommonDomeVent1;
        private ParticlesComponent mCommonDomeVent2;
        private ParticlesComponent mHeaderVent1;
        private ParticlesComponent mHeaderVent2;

        private Entity mStarshipInfoPanel;
        private Entity mVelocityEntity;
        private Entity mAltitudeEntity;
        private Entity mUnloadCargoButton;
        private Entity mLoadCargoButton;
        private UIPanelComponent mPanel;
        private UITextComponent mVelocityText;
        private UITextComponent mAltitudeText;
        private UIButtonComponent mUnloadCargoButtonComponent;
        private UIButtonComponent mLoadCargoButtonComponent;
        private TransformComponent mPanelTransform;

        private LandingState landingState = LandingState.BellyFlopFreeFall;
        private float flipStartTime = 0f;
        private float GimbalTrackingRate = 90.0f;
        private float elapsedTime = 0f;
        private Vector3 flipAxis;
        private float lastPitch = 180f;
        private float smoothedAngVel = 0f;
        private bool mFlipTriggerArmed = false;

        // --- Engine control state ---
        private float currentThrottle = 0f;
        private bool enginesActive = false;
        private int mLitEngineCount = 0;
        private const float MinEngineThrottle = 0.05f;  

        private bool mLegsDeployed = false;

        private Vector2 mPreviousPos;
        private bool mIsDragging;
        private float mTotalTime;

        private CargoState mCargoState = CargoState.None;
        private enum UnloadingStep { Idle, AnimationPlaying, ToRamp, RotateDown, DownSlope, RotateUp, Clear, Done }
        private UnloadingStep mUnloadingSequence = UnloadingStep.Idle;
        
        private Entity mCargoOne;
        private Entity mCargoTwo;
        private TransformComponent mCargoOneTC;
        private TransformComponent mCargoTwoTC;
        private MoveableComponent mCargoOneMC;
        private MoveableComponent mCargoTwoMC;
        
        private UITextComponent mStateText;
        private UITextComponent mRadarModeText;

        void OnCreate()
        {       	
            mStarship = this;
            mRS1 = FindChildEntityByName(this.Name, "RaptorSea1");
            mRS2 = FindChildEntityByName(this.Name, "RaptorSea2");
            mRS3 = FindChildEntityByName(this.Name, "RaptorSea3");

            mStarshipInfoPanel = FindChildEntityByName(mStarship.GetComponent<TagComponent>().Tag, "InfoPopup");
            mPanel = mStarshipInfoPanel.GetComponent<UIPanelComponent>();
            mVelocityEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "VelocityValueText");
            mAltitudeEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "AltitudeValueText");
            mUnloadCargoButton = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "UnloadCargoButton");
            mLoadCargoButton = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "LoadCargoButton");
            mPanelTransform = mStarshipInfoPanel.GetComponent<TransformComponent>();
            mVelocityText = mVelocityEntity.GetComponent<UITextComponent>();
            mAltitudeText = mAltitudeEntity.GetComponent<UITextComponent>();
            mUnloadCargoButtonComponent = mUnloadCargoButton.GetComponent<UIButtonComponent>();
            mLoadCargoButtonComponent = mLoadCargoButton.GetComponent<UIButtonComponent>();
            mTotalTime = 0.0f;

            mRigidBody = this.GetComponent<RigidBodyComponent>();
            mShipTransform = this.GetComponent<TransformComponent>();
            mBoxCollider = this.GetComponent<BoxColliderComponent>();
            mMesh = this.GetComponent<MeshComponent>();

            mRaptorSea1TC = mRS1.GetComponent<TransformComponent>();
            mRaptorSea2TC = mRS2.GetComponent<TransformComponent>();
            mRaptorSea3TC = mRS3.GetComponent<TransformComponent>();

            mRS1Particles = mRS1.GetComponent<ParticlesComponent>();
            mRS2Particles = mRS2.GetComponent<ParticlesComponent>();
            mRS3Particles = mRS3.GetComponent<ParticlesComponent>();

            mCargoState = CargoState.None;

            mFullLifeTime = mRS1Particles.MaxLifeTime;
            mFullSpawnDelay = mRS1Particles.SpawnDelay;
            mFullStartIntensity = mRS1Particles.StartIntensity;

            mDustKickupEntity = FindChildEntityByName(this.Name, "DustKickup");
            mDustParticles = mDustKickupEntity.GetComponent<ParticlesComponent>();
            mDustTransform = mDustKickupEntity.GetComponent<TransformComponent>();

            mAftVent1 = FindChildEntityByName(this.Name, "AftVent1").GetComponent<ParticlesComponent>();
            mAftVent2 = FindChildEntityByName(this.Name, "AftVent2").GetComponent<ParticlesComponent>();
            mCommonDomeVent1 = FindChildEntityByName(this.Name, "CommonDomeVent1").GetComponent<ParticlesComponent>();
            mCommonDomeVent2 = FindChildEntityByName(this.Name, "CommonDomeVent2").GetComponent<ParticlesComponent>();
            mHeaderVent1 = FindChildEntityByName(this.Name, "HeaderVent1").GetComponent<ParticlesComponent>();
            mHeaderVent2 = FindChildEntityByName(this.Name, "HeaderVent2").GetComponent<ParticlesComponent>();
            
            Entity raptorSoundEntity = FindChildEntityByName(this.Name, "RaptorAudio");
            if(raptorSoundEntity != null)
           		mRaptorSound = raptorSoundEntity.GetComponent<AudioComponent>();
           	else
           		Toast.Console.LogWarning("[Landing] no 'RaptorSound' child entity, the raptor engines will be silent");
            
            // Set up cargo data
            mCargoOne = this.FindDecententByName(mStarship.ID, "Rover1");
            mCargoTwo = this.FindDecententByName(mStarship.ID, "Rover2");
            mCargoOneTC = mCargoOne.GetComponent<TransformComponent>();
            mCargoTwoTC = mCargoTwo.GetComponent<TransformComponent>();
            mCargoOneMC = mCargoOne.GetComponent<MoveableComponent>();
            mCargoTwoMC = mCargoTwo.GetComponent<MoveableComponent>();
            
            Entity stateEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "StateValueText");
            if(stateEntity != null)
            	mStateText = stateEntity.GetComponent<UITextComponent>();
            else
            	Toast.Console.LogWarning("[Landing] no 'StateValueText' under InfoPopup, the flight state will not be shown");
            	
            Entity radarModeEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "RadarModeValueText");
            if(radarModeEntity != null)
            	mRadarModeText = radarModeEntity.GetComponent<UITextComponent>();
            else
 				Toast.Console.LogWarning("[Landing] no 'RadarModeValueText' under InfoPopup, the radar mode will not be shown");
 				
 			if(mStateText != null)
            	mStateText.Text = GetStateDisplayName(landingState);	
        }

        bool OnEvent(Event e)
        {
            if (e.IsMouseButtonPressed(MouseCode.ButtonLeft))
            {           	
            	mPanel.Visible = true;
            	return false;
            }
                
        	return false;
        }

        void OnUpdate(float ts)
        {
            elapsedTime += ts;

            float radialAltitude = GetRadialAltitude(); 
			float laserBlend = GetLaserBlend(radialAltitude);
			float altitude = GetAltitude();

            float radialVel = GetRadialVelocity();
            float descentSpeed = Math.Max(0.0f, -radialVel);
            float pitch = GetPitchFromVertical();
            float angVel = GetAngularVelocityPitch(pitch, ts);
            float gravity = (float)Planet.Gravity;

            switch (landingState)
            {
                case LandingState.BellyFlopFreeFall:
                    UpdateBellyFreeFall(altitude, descentSpeed, pitch, gravity, laserBlend);
                    break;
                case LandingState.FlipPrepare:
                    UpdateFlipPrepare(altitude, descentSpeed, pitch, gravity, ts);
                    break;
                case LandingState.FlipInitiate:
                    UpdateFlipInitiate(altitude, descentSpeed, pitch, angVel, gravity, ts);
                    break;
                case LandingState.FlipArrest:
                    UpdateFlipArrest(altitude, descentSpeed, pitch, angVel, gravity);
                    break;
                case LandingState.LandingBurn:
                    UpdateLandingBurn(altitude, descentSpeed, pitch, angVel, gravity);
                    break;
                case LandingState.TerminalDescent:
                    UpdateTerminalDescent(altitude, descentSpeed, pitch, angVel, gravity);
                    break;
                case LandingState.Landed:
                    break;
            }

            // Apply thrust from all active engines every frame
            ApplyThrust(ts);
            UpdateEngineRamp();
            UpdateRaptorSound(ts);
            UpdateGroundDust(altitude);
            UpdateVents();
            UpdateCargo();

            // Info Panel
            if (mPanel.Visible)
            {
            	UpdateCargoButtons();
            	
                if (mTotalTime > 0.05f)
                {
                    float linearVelocity = Vector3.Length(mRigidBody.LinearVelocity);

                    mVelocityText.Text = $"{linearVelocity:F1} m/s";
                    mAltitudeText.Text = $"{altitude:F1} m";
                    
                    if(mRadarModeText != null)
                    	mRadarModeText.Text = laserBlend >= 0.5f ? "Laser" : "Radial";
                }

                if (mTotalTime > 0.2f)
                    mTotalTime -= 0.2f;

                mTotalTime += ts;
            }
        }

        private void UpdateBellyFreeFall(float altitude, float descentSpeed, float pitch, float gravity, float laserBlend)
        {
        	if(laserBlend < 1.0f)
        		return;

            float triggerAlt = ComputeTriggerAltitude(descentSpeed, gravity);

			if(!mFlipTriggerArmed)
			{
				mFlipTriggerArmed = true;
				
				if(altitude < triggerAlt)
					Toast.Console.LogWarning($"[Landing] Flip trigger armed late: altitude={altitude:F0}m is already below trigger={triggerAlt:F0}m (laserBlend reached 1.0 too low, or speed too high)");	
			}

            if (altitude <= triggerAlt)
            {
                // Capture the ship's local Z axis in world space — this is the flip axis
                Vector3 forward = mShipTransform.WorldRight;
                flipAxis = Vector3.Normalize(forward);

                TransitionTo(LandingState.FlipPrepare);
            }
        }

        private void UpdateFlipPrepare(float altitude, float descentSpeed, float pitch, float gravity, float dt)
        {
            SetGimbalAngle(FlipGimbalAngleDeg);

            // Check if gimbal is in position
            bool gimbalReady = mRaptorSea1TC.HasReachedTargetRotation(0.1f) && mRaptorSea2TC.HasReachedTargetRotation(0.1f) && mRaptorSea3TC.HasReachedTargetRotation(0.1f);

            if (gimbalReady)
            {
                flipStartTime = GetTime();

                TransitionTo(LandingState.FlipInitiate);

                SetEngineActive(true);
            }
        }

        private void UpdateFlipInitiate(float altitude, float descentSpeed, float pitch, float angVel, float gravity, float dt)
        {
            // Transition to arrest phase when we're getting close to vertical
            // Use a larger transition zone so the PD controller has room to work
            float arrestTransitionAngle = PitchVerticalThresh;  // e.g., 40° from vertical

            if (Math.Abs(pitch) < arrestTransitionAngle)
            {
                TransitionTo(LandingState.FlipArrest);
                return;
            }

            // Safety: if flip is taking way too long, something is wrong
            float elapsed = GetTime() - flipStartTime;
            if (elapsed > FlipSequenceTime)
            {
                TransitionTo(LandingState.FlipArrest);
                return;
            }

            // Keep gimbal at flip angle — the torque is doing the work
            SetGimbalAngle(FlipGimbalAngleDeg);
            SetThrottle(FlipThrottle);
        }

        private void UpdateFlipArrest(float altitude, float descentSpeed, float pitch, float angVel, float gravity)
        {
            float lateralInPlane = GetLateralSpeedInPlane();
			float pitchTarget = Clamp(-LateralTiltGain * lateralInPlane, -MaxLateralTilt, MaxLateralTilt);

			float gimbalCommand = ArrestKp * (pitch - pitchTarget) + ArrestKd * angVel;
			gimbalCommand = Clamp(gimbalCommand, -MaxArrestGimbal, MaxArrestGimbal);
			
            // Throttle proportional to how much rotation remains
            // High angVel or large pitch = high throttle for authority
            // Near vertical and slow = minimal throttle to preserve descent speed
            float pitchNeed = Math.Abs(pitch) / 90.0f;          // 0 at vertical, 1 at horizontal
            float angVelNeed = Math.Abs(angVel) / 100.0f;       // 0 when stopped, 1 at 100°/s
            float need = Math.Max(pitchNeed, angVelNeed);        // Whichever is more urgent
            need = Clamp(need, 0.0f, 1.0f);

            float throttle = MinArrestThrottle + need * (ArrestThrottle - MinArrestThrottle);

            SetGimbalAngle(gimbalCommand);
            SetThrottle(throttle);

			bool nearVertical = Math.Abs(pitch) < 6.0f;
			bool rotationStopped = Math.Abs(angVel) < AngVelDeadband;
			bool driftKilled = Math.Abs(lateralInPlane) < DriftKillSpeed;

			if (nearVertical && rotationStopped && driftKilled)
			{
			    TransitionTo(LandingState.LandingBurn);
			    return;
			}

			// Guards: never spend the landing burn's own altitude, and never brake so far that
			// three engines at minimum throttle can't let the ship descend any more.
			if (altitude <= ComputeBurnAltitude(descentSpeed, gravity))
			{
			    Toast.Console.LogWarning($"[Landing] Arrest handed over early: burn altitude reached with lateral={lateralInPlane:F1} m/s");
			    TransitionTo(LandingState.LandingBurn);
			    return;
			}

			if (descentSpeed < 2.0f * TerminalDescentSpeed)
			{
			    Toast.Console.LogWarning($"[Landing] Arrest handed over early: descent slowed to {descentSpeed:F1} m/s with lateral={lateralInPlane:F1} m/s");
			    TransitionTo(LandingState.LandingBurn);
			}
        }

		private float GetLateralSpeedInPlane()
		{
		    Vector3 radialUp = GetRadialUp();
		    Vector3 lateralDir = Vector3.Normalize(Vector3.Cross(flipAxis, radialUp));
		    return Vector3.Dot(mRigidBody.LinearVelocity, lateralDir);
		}

        private void UpdateLandingBurn(float altitude, float descentSpeed, float pitch, float angVel, float gravity)
        {
            UpdateLegDeployment(altitude);

            float fadeRange = Math.Max(LateralTiltFadeStartAltitude - TerminalDescentAltitude, 1.0f);
            float tiltFraction = Clamp((altitude - TerminalDescentAltitude) / fadeRange, 0.0f, 1.0f);
            float maxTilt = TerminalMaxTilt + (MaxLateralTilt - TerminalMaxTilt) * tiltFraction;
            UpdateLandingAttitude(pitch, angVel, maxTilt, LateralTiltGain);

            float heightAboveTerminal = altitude - TerminalDescentAltitude;
            if(heightAboveTerminal <= 1.0f)
            {
                TransitionTo(LandingState.TerminalDescent);
                return;
            }

			float desiredDecel = (descentSpeed * descentSpeed - TerminalDescentSpeed * TerminalDescentSpeed) / (2.0f * heightAboveTerminal);
			float totalThrust = MaxThrustNewtons * mLitEngineCount;
			float throttle = (desiredDecel + gravity) * mRigidBody.Mass / totalThrust;

			// Too little thrust needed for this many engines: shut down to the terminal-descent count, once
			if (throttle < MinEngineThrottle && mLitEngineCount > TerminalDescentEngineCount)
			{
			    SetLitEngineCount(TerminalDescentEngineCount);
			    Toast.Console.LogInfo($"[Landing] Early engine shutdown at altitude={altitude:F0}m: {ActiveEngineCount} engines can't throttle low enough");

			    totalThrust = MaxThrustNewtons * mLitEngineCount;
			    throttle = (desiredDecel + gravity) * mRigidBody.Mass / totalThrust;
			}

			SetThrottle(Clamp(throttle, MinEngineThrottle, 1.0f));
        }

        private void UpdateTerminalDescent(float altitude, float descentSpeed, float pitch, float angVel, float gravity)
        {
            UpdateLegDeployment(altitude);

            float fadeBand = Math.Max(TerminalTiltFadeAltitude - TerminalUprightAltitude, 0.1f);
            float leanFraction = Clamp((altitude - TerminalUprightAltitude) / fadeBand, 0.0f, 1.0f);
            UpdateLandingAttitude(pitch, angVel, TerminalMaxTilt * leanFraction, TerminalTiltGain);

            float heightFraction = Clamp(altitude / Math.Max(TerminalDescentAltitude, 1.0f), 0.0f, 1.0f);
            float targetSpeed = TargetTouchdownSpeed + (TerminalDescentSpeed - TargetTouchdownSpeed) * heightFraction;

            float extraDecel = TerminalDescentGain  * (descentSpeed - targetSpeed);
            float totalThrust = MaxThrustNewtons * mLitEngineCount;
            float throttle = (gravity + extraDecel) * mRigidBody.Mass / totalThrust;

            SetThrottle(Clamp(throttle, MinEngineThrottle, 1.0f));

            CheckTouchdown(altitude, descentSpeed, pitch);
        }

        private void UpdateLegDeployment(float altitude)
        {
            if(mLegsDeployed || altitude >= LegDeployAltitude)
                return;

            mMesh.PlayAnimation("LegUnfold");
            mBoxCollider.Size = new Vector3(8.0f, 25.954125f, 5.3f);
            mBoxCollider.Offset = new Vector3(0.0f, -0.70825f, 0.0f);
            mLegsDeployed = true;
            Toast.Console.LogInfo($"[Landing] Legs deploying at altitude={altitude:F0}m");
        }

        private void UpdateLandingAttitude(float pitch, float angVel, float maxTilt, float tiltGain)
        {
            float lateralInPlane = GetLateralSpeedInPlane();
            float pitchTarget = Clamp(-tiltGain * lateralInPlane, -maxTilt, maxTilt);
            
            float gimbalCommand = ArrestKp * (pitch - pitchTarget) + ArrestKd * angVel;
            gimbalCommand =  Clamp(gimbalCommand, -MaxArrestGimbal * 0.5f, MaxArrestGimbal * 0.5f);
            SetGimbalAngle(gimbalCommand);
        }

        private void CheckTouchdown(float altitude, float descentSpeed, float pitch)
        {
            if(altitude >= 0.5f || descentSpeed >= TargetTouchdownSpeed + 1.0f)
                return;

            Toast.Console.LogInfo($"[Landing] touchdown at speed={descentSpeed:F2}m/s pitch={pitch:F1}°");
            Toast.Console.LogInfo($"[Landing] linear velocity={mRigidBody.LinearVelocity:F2}m/s at touchdown");  

            SetEngineActive(false);
            SetThrottle(0.0f);
            SetGimbalAngle(0.0f);
            mRigidBody.AngularDamping = 2.0f;
            TransitionTo(LandingState.Landed); 
        }

        private void TransitionTo(LandingState newState)
        {
            Toast.Console.LogInfo($"[Landing] Transitioning from {landingState} to {newState}");

            if(newState == LandingState.TerminalDescent)
                SetLitEngineCount(TerminalDescentEngineCount);

            if (newState == LandingState.Landed)
            {
                mLegsDeployed = false;
                mLandedTime = GetTime();
            }

            landingState = newState;
            
            if(mStateText != null)
            	mStateText.Text = GetStateDisplayName(newState);
        }
        
        private static string GetStateDisplayName(LandingState state)
        {
        	switch(state)
        	{
        		case LandingState.ReentryInterface: 	return "Reentry Interface";
        		case LandingState.BellyFlopFreeFall: 	return "Belly-Flop";
        		case LandingState.FlipPrepare: 			return "Landing Flip";
        		case LandingState.FlipInitiate: 		return "Landing Flip";
        		case LandingState.FlipArrest: 			return "Landing Flip";
        		case LandingState.LandingBurn: 			return "Landing Burn";
                case LandingState.TerminalDescent:      return "Terminal Descent";
        		case LandingState.Landed: 				return "Landed";
        	}
        	
        	return "";
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp(t, 0f, 1f);
        }

		private float ComputeBurnAltitude(float descentSpeed, float gravity)
		{
		    float totalThrust = MaxThrustNewtons * ActiveEngineCount;
		    float planDecel = totalThrust * LandingBurnPlanThrottle / mRigidBody.Mass - gravity;
		    if (planDecel <= 0.1f)
		        return 99999.0f;

		    float speedToShed = Math.Max(descentSpeed * descentSpeed - TerminalDescentSpeed * TerminalDescentSpeed, 0.0f);
		    return speedToShed / (2.0f * planDecel) + TerminalDescentAltitude;
		}

        private float ComputeTriggerAltitude(float descentSpeed, float gravity)
        {
            float totalThrust = MaxThrustNewtons * ActiveEngineCount;
            float planDecel = totalThrust * LandingBurnPlanThrottle / mRigidBody.Mass - gravity;

            if(planDecel <= 0.1f)
            {
                Toast.Console.LogWarning("[Landing] Insufficient thrust to land at LandingBurnPlanThrottle!");
                return 99999.0f;
            }

            float sequenceAltitude = descentSpeed * FlipSequenceTime - FlipSequenceAltitudeOffset;

            float burnStartSpeed = Math.Max(descentSpeed - FlipSequenceSpeedLoss, 0.0f);
            
			float burnAltitude = ComputeBurnAltitude(burnStartSpeed, gravity);

            float triggerAltitude = sequenceAltitude + burnAltitude + SafetyMarginMeters;

            return triggerAltitude;
        }
        
        private Vector3 GetRadialUp()
        {
            // [API] You need access to the ship's world position here.
            //       Replace with however your scripting API exposes entity translation.
            //       e.g. Entity.Transform.Translation, or an InternalCalls getter.
            Vector3 shipPos = mShipTransform.Translation;  // [API] adjust to your accessor
            Vector3 planetCenter = Planet.Translation;

            Vector3 radial = new Vector3(shipPos.X - planetCenter.X, shipPos.Y - planetCenter.Y, shipPos.Z - planetCenter.Z);

            // Normalize (with safety for zero-distance edge case)
            float length = (float)Math.Sqrt(radial.X * radial.X + radial.Y * radial.Y + radial.Z * radial.Z);
            if (length < 0.001f)
                return new Vector3(0.0f, 1.0f, 0.0f); // Fallback

            float inv = 1.0f / length;
            return new Vector3(radial.X * inv, radial.Y * inv, radial.Z * inv);
        }

        private float GetRadialVelocity()
        {
            Vector3 velocity = mRigidBody.LinearVelocity; 
            Vector3 radialUp = GetRadialUp();

            // Dot product: project velocity onto the radial direction
            return velocity.X * radialUp.X + velocity.Y * radialUp.Y + velocity.Z * radialUp.Z;
        }
        
        private float GetRadialAltitude()
        {
        	return mBoxCollider.RadialAltitude;
        }
        
        private float GetLaserAltitude()
        {
			return mBoxCollider.Altitude;
        }
        
        private float GetLaserBlend(float radialAltitude)
        {
        	float range = LaserAcquireAltitude - LaserLockAltitude;
        	
        	if(range <= 0.0f)
        		return radialAltitude <= LaserLockAltitude ? 1.0f : 0.0f;
        		
        	float t = Clamp((LaserAcquireAltitude - radialAltitude) / range, 0.0f, 1.0f);	
        	
        	return t * t * (3.0f - 2.0f * t);
        }
        
        private float GetAltitude()
        {
			float radial = GetRadialAltitude();
			float blend =  GetLaserBlend(radial);
			
			if(blend <= 0.0f)
				return radial;
				
			float laser = GetLaserAltitude();
			
			if(blend >= 1.0f)
				return laser;
				
			return Lerp(radial, laser, blend);	
        }

        private float GetPitchFromVertical()
        {
            Vector3 shipUp = mShipTransform.WorldUp;
            Vector3 radialUp = GetRadialUp();

            // Project the angle onto the flip plane using atan2
            // This gives a smooth, continuous signed angle with no sign detection needed
            float dot = shipUp.X * radialUp.X + shipUp.Y * radialUp.Y + shipUp.Z * radialUp.Z;

            // cross(radialUp, shipUp) projected onto the stored flip axis = sin of the angle
            Vector3 cross = new Vector3(
                radialUp.Y * shipUp.Z - radialUp.Z * shipUp.Y,
                radialUp.Z * shipUp.X - radialUp.X * shipUp.Z,
                radialUp.X * shipUp.Y - radialUp.Y * shipUp.X
            );
            float sinAngle = cross.X * flipAxis.X + cross.Y * flipAxis.Y + cross.Z * flipAxis.Z;

            return (float)Math.Atan2(sinAngle, dot) * (180.0f / (float)Math.PI);
        }

        private void SetEngineActive(bool active)
        {
            if (active && !enginesActive)
                mIgnitionTime = GetTime();

			enginesActive = active;    
            SetLitEngineCount(active ? ActiveEngineCount : 0);
        }

        private void SetLitEngineCount(int count)
        {
            mLitEngineCount = count;
            mRS1Particles.Emitting = count >= 1;
            mRS2Particles.Emitting = count >= 2;
            mRS3Particles.Emitting = count >= 3;
        }

        private void SetGimbalAngle(float degrees, float slewRate = -1f)
        {
            if (slewRate < 0f)
                slewRate = GimbalTrackingRate;  // Default to fast tracking

            mRaptorSea1TC.AngularSpeed = slewRate;
            mRaptorSea1TC.SetTargetRotation(degrees, 0.0f, 0.0f);
            mRaptorSea2TC.AngularSpeed = slewRate;
            mRaptorSea2TC.SetTargetRotation(degrees, 0.0f, 0.0f);
            mRaptorSea3TC.AngularSpeed = slewRate;
            mRaptorSea3TC.SetTargetRotation(degrees, 0.0f, 0.0f);
        }

        private void SetThrottle(float throttle01)
        {
            currentThrottle = Clamp(throttle01, 0f, 1f);
        }

        private void ApplyThrust(float dt)
        {
            if (!enginesActive || currentThrottle <= 0f)
                return;

            // Total thrust from all engines, applied at a single center point
            float totalThrust = MaxThrustNewtons * mLitEngineCount * currentThrottle;

            // Thrust direction from the ship's rotation + gimbal
            // Use engine 1's gimbal angle (all three are identical)
            Quaternion shipRot = mShipTransform.Rotation;
            Quaternion engineLocalRot = mRaptorSea1TC.Rotation;
            Quaternion engineWorldRot = Quaternion.Multiply(shipRot, engineLocalRot);
            Vector3 thrustDir = Vector3.Normalize(Vector3.Rotate(engineWorldRot, new Vector3(0.0f, 1.0f, 0.0f)));

            // Application point: center of the three engines in local space,
            // then transformed to world space
            Vector3 centerLocal = new Vector3(0.0f, mRaptorSea1TC.Translation.Y, 0.0f);
            Vector3 centerWorld = mShipTransform.Translation + Vector3.Rotate(shipRot, centerLocal);

            Vector3 impulse = thrustDir * totalThrust * dt;
            PhysicsEngine.ApplyLinearImpulseAtPoint(this.ID, impulse, centerWorld);
        }

        private float GetAngularVelocityPitch(float currentPitch, float dt)
        {
            if (dt <= 0.0001f)
                return smoothedAngVel;

            float raw = (currentPitch - lastPitch) / dt;
            lastPitch = currentPitch;

            smoothedAngVel = smoothedAngVel * 0.7f + raw * 0.3f;
            return smoothedAngVel;
        }

        private float GetTime()
        {
            return elapsedTime;
        }

        private void UpdateEngineRamp()
        {
            if (!enginesActive || mIgnitionTime < 0.0f)
                return;

            float t = Clamp((GetTime() - mIgnitionTime) / IgnitionRampTime, 0.0f, 1.0f);

            float lifeTime = Lerp(IgnitionLifeTimeStart, mFullLifeTime, t);
            float intensity = Lerp(IgnitionIntensityStart, mFullStartIntensity, t);

            // Density: fewer particles early. Guard against ever reaching 0
            float spawnDelay = Lerp(mFullSpawnDelay * IgnitionSpawnDelayMult, mFullSpawnDelay, t);
            spawnDelay = Math.Max(spawnDelay, 0.00001f);

            ApplyPlumeSettings(lifeTime, spawnDelay, intensity);
        }
        
        private void UpdateRaptorSound(float dt)
        {
        	if(mRaptorSound == null)
        		return;
        		
        	float target = enginesActive ? Lerp(RaptorSoundMinVolume, 1.0f, currentThrottle) : 0.0f;
        	
        	float blend = 1.0f - (float)Math.Exp(-dt / Math.Max(RaptorSoundResponse, 0.001f));
        	mRaptorSoundLevel += (target - mRaptorSoundLevel) * blend;
        	
        	if(enginesActive && !mRaptorSound.IsPlaying)
        		mRaptorSound.Play();
        		
        	if(!enginesActive && mRaptorSoundLevel < 0.001f)
        	{
        		if(mRaptorSound.IsPlaying)
        			mRaptorSound.Stop();
        			
        		mRaptorSoundLevel = 0.0f;
        		return;
        	}
        	
        	mRaptorSound.Volume = mRaptorSoundLevel;
        	mRaptorSound.Pitch = Lerp(RaptorSoundMinPitch, RaptorSoundMaxPitch, currentThrottle);
        }

        private void ApplyPlumeSettings(float lifeTime, float spawnDelay, float intensity)
        {
            mRS1Particles.MaxLifeTime = lifeTime;
            mRS2Particles.MaxLifeTime = lifeTime;
            mRS3Particles.MaxLifeTime = lifeTime;

            mRS1Particles.SpawnDelay = spawnDelay;
            mRS2Particles.SpawnDelay = spawnDelay;
            mRS3Particles.SpawnDelay = spawnDelay;

            mRS1Particles.StartIntensity = intensity;
            mRS2Particles.StartIntensity = intensity;
            mRS3Particles.StartIntensity = intensity;
        }

        private void UpdateGroundDust(float altitude)
        {
            float exhaustSpeed = Math.Abs(mRS1Particles.Velocity.Y);
            float plumeReach = exhaustSpeed * mFullLifeTime * DustPlumeReachMargin;

            if (!enginesActive)
            {
                mDustParticles.Emitting = false;
                return;
            }

            Quaternion shipRot = mShipTransform.Rotation;
            Quaternion engineLocalRot = mRaptorSea1TC.Rotation;
            Quaternion engineWorldRot = Quaternion.Multiply(shipRot, engineLocalRot);

            Vector3 plumeDir = Vector3.Normalize(Vector3.Rotate(engineWorldRot, new Vector3(0.0f, -1.0f, 0.0f)));
            Vector3 radialUp = GetRadialUp();

            float alignment = -(plumeDir.X * radialUp.X + plumeDir.Y * radialUp.Y + plumeDir.Z * radialUp.Z);

            if (alignment < 0.1f)
            {
                // Plume horizontal or firing upward: no ground interaction.
                mDustParticles.Emitting = false;
                return;
            }

            float distanceToGround = altitude / alignment;

            Vector3 plumeDirShipLocal = Vector3.Rotate(engineLocalRot, new Vector3(0f, -1f, 0f));
            Vector3 engineLocalPos = mRaptorSea1TC.Translation;

            mDustTransform.Translation = engineLocalPos + plumeDirShipLocal * distanceToGround;

            if (distanceToGround > plumeReach)
            {
                mDustParticles.Emitting = false;
                return;
            }

            float overlap = Clamp(1.0f - (distanceToGround / plumeReach), 0f, 1f);
            overlap = overlap * overlap;

            float intensity = overlap;

            mDustParticles.Emitting = true;

            mDustParticles.SpawnDelay = Lerp(DustSpawnDelayFar, DustSpawnDelayNear, intensity);
            mDustParticles.Velocity = new Vector3(Lerp(DustOutwardFar, DustOutwardNear, intensity), Lerp(DustUpwardFar, DustUpwardNear, intensity), 0f);
            mDustParticles.SpawnDelay = Lerp(DustSpawnDelayFar, DustSpawnDelayNear, intensity);
        }

        private void UpdateVents() 
        {
            // Seconds since touchdown, or -1 while still airborne.
            float sinceLanded = (mLandedTime >= 0f) ? (GetTime() - mLandedTime) : -1f;

            // Aft vents: belly-flop and gimbal prep only
            // Off the moment FlipInitiate begins, since that's engine ignition.
            bool aftVenting = landingState == LandingState.BellyFlopFreeFall || landingState == LandingState.FlipPrepare;

            mAftVent1.Emitting = aftVenting;
            mAftVent2.Emitting = aftVenting;

            // Common dome vents: whole descent, plus a tail after landing 
            // sinceLanded is -1 while airborne, so the second half of the
            // condition only ever engages once touchdown has happened.
            bool commonVenting = landingState != LandingState.Landed || sinceLanded < CommonDomeVentPostLandingTime;

            mCommonDomeVent1.Emitting = commonVenting;
            mCommonDomeVent2.Emitting = commonVenting;

            // Header vents: start at touchdown, run for a fixed duration
            bool headerVenting = landingState == LandingState.Landed && sinceLanded < HeaderVentDuration;

            mHeaderVent1.Emitting = headerVenting;
            mHeaderVent2.Emitting = headerVenting;
        }
        
        private void UpdateCargo()
        {
        	if(mCargoState == CargoState.LoadingCargo && mMesh.IsAnimationComplete("UnloadCargo"))
        	{
        		bool roversOutside = mUnloadingSequence == UnloadingStep.Done;
        		mCargoState = roversOutside ? CargoState.UnloadedCargo : CargoState.None;
        	}
        	
        	switch (mUnloadingSequence)
            {
                case UnloadingStep.AnimationPlaying:
                    if (mMesh.IsAnimationComplete("UnloadCargo"))
                    {
                        mCargoOneTC.TranslationSpeed = CargoTranslationSpeed;
                        mCargoTwoTC.TranslationSpeed = CargoTranslationSpeed;
                        Vector3 forwardR1 = mCargoOneTC.WorldRight;
                        Vector3 forwardR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + forwardR1 * RampApproachDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + forwardR2 * RampApproachDistance);
                        mUnloadingSequence = UnloadingStep.ToRamp;
                    }
                    break;

                case UnloadingStep.ToRamp:
                    if (mCargoOneTC.HasReachedTargetTranslation() && mCargoTwoTC.HasReachedTargetTranslation())
                    {
                        mCargoOneTC.AngularSpeed = CargoRotationSpeed;
                        mCargoTwoTC.AngularSpeed = CargoRotationSpeed;
                        mCargoOneTC.SetTargetRotationDelta(0.0f, 0.0f, -SlopeAngle);
                        mCargoTwoTC.SetTargetRotationDelta(0.0f, 0.0f, -SlopeAngle);
                        mUnloadingSequence = UnloadingStep.RotateDown;
                    }
                    break;

                case UnloadingStep.RotateDown:
                    if (mCargoOneTC.HasReachedTargetRotation(0.01f) && mCargoTwoTC.HasReachedTargetRotation(0.01f))
                    {
                        Vector3 slopeDirR1 = mCargoOneTC.WorldRight;
                        Vector3 slopeDirR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + slopeDirR1 * SlopeDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + slopeDirR2 * SlopeDistance);
                        mUnloadingSequence = UnloadingStep.DownSlope;
                    }
                    break;

                case UnloadingStep.DownSlope:
                    if (mCargoOneTC.HasReachedTargetTranslation() && mCargoTwoTC.HasReachedTargetTranslation())
                    {
                        mCargoOneTC.SetTargetRotationDelta(0.0f, 0.0f, +SlopeAngle);
                        mCargoTwoTC.SetTargetRotationDelta(0.0f, 0.0f, +SlopeAngle);
                        mUnloadingSequence = UnloadingStep.RotateUp;
                    }
                    break;

                case UnloadingStep.RotateUp:
                    if (mCargoOneTC.HasReachedTargetRotation(0.01f) && mCargoTwoTC.HasReachedTargetRotation(0.01f))
                    {
                        Vector3 forwardR1 = mCargoOneTC.WorldRight;   // now level, forward is horizontal again
                        Vector3 forwardR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + forwardR1 * ClearDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + forwardR2 * ClearDistance);
                        mUnloadingSequence = UnloadingStep.Clear;
                    }
                    break;

                case UnloadingStep.Clear:
                    if (!mCargoOneTC.IsTranslating() && !mCargoTwoTC.IsTranslating())
                    {
                        mCargoOne.Unparent();
                        mCargoTwo.Unparent();
                        mCargoOneMC.IsActive = true;   // now accepts MoveTo
                        mCargoTwoMC.IsActive = true;   // now accepts MoveTo
                        mUnloadingSequence = UnloadingStep.Done;
                        mCargoState = CargoState.UnloadedCargo;
                    }
                    break;
            }
        }
        
        private void UpdateCargoButtons()
        {
        	if(landingState != LandingState.Landed)
        	{
        		mUnloadCargoButtonComponent.Visible = false;
        		mLoadCargoButtonComponent.Visible = false;
        		
        		return;
        	}
        	
        	bool showUnload	= mCargoState == CargoState.None || mCargoState == CargoState.UnloadingCargo;
        	
        	mUnloadCargoButtonComponent.Visible = showUnload;
        	mLoadCargoButtonComponent.Visible = !showUnload;
        	
        	mUnloadCargoButtonComponent.Toggled = mCargoState == CargoState.UnloadingCargo;
        	mLoadCargoButtonComponent.Toggled = mCargoState == CargoState.LoadingCargo;
        }
        
        public void RequestDeorbit() 
        { 
        	Toast.Console.LogInfo("Deorbit requested!");
        }
        
        public void OnUnloadCargoPressed()
        {
        	if(mCargoState == CargoState.None)
        	{
				mMesh.PlayAnimation("UnloadCargo");
				mCargoState = CargoState.UnloadingCargo;
				mUnloadingSequence = UnloadingStep.AnimationPlaying; 
				return;
        	}
        	
			if(mCargoState == CargoState.UnloadingCargo && mUnloadingSequence == UnloadingStep.AnimationPlaying)
			{
				mMesh.PlayReverseAnimation("UnloadCargo");
				mCargoState = CargoState.LoadingCargo;
				mUnloadingSequence = UnloadingStep.Idle; 
			}
        }
        
        public void OnLoadCargoPressed()
        {
        	if(mCargoState == CargoState.UnloadedCargo)
        	{
				mMesh.PlayReverseAnimation("UnloadCargo");
				mCargoState = CargoState.LoadingCargo;
				return;
			}
			
			bool rampStillMoving = !mMesh.IsAnimationComplete("UnloadCargo");
			
			if(mCargoState == CargoState.LoadingCargo && mUnloadingSequence ==  UnloadingStep.Idle && rampStillMoving)
			{
				mMesh.PlayAnimation("UnloadCargo");
				mCargoState = CargoState.UnloadingCargo;
				mUnloadingSequence = UnloadingStep.AnimationPlaying;   
			}
        }
    }
}
