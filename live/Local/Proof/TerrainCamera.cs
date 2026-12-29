using System;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

internal sealed partial class FieldProof
{
    internal TerrainPictures TerrainPhotos;

    // Reuse this tick's measured rig on both sides. A
    // camera layer or a projected hip cannot establish a clear line of sight.
    private object ObserveTerrainPhoto(Snapshot s,bool tracking)
    {
        try
        {
            if (BankLoadTrial.Enabled && (!tracking || TerrainPhotos.Taken)) return null;
            bool swim=RoofTrial.ModeName=="Swim";
            object body=swim ? s.swim : s.impact ?? s.roof;
            int frame=Time.frameCount;
            if (Live.Get(body,"frame") is not int tick || tick!=frame ||
                Live.Get(body,"rider") is not int rider || rider<=0 ||
                Live.Get(body,"local") is not bool local || local!=(rider==s.me) ||
                s.mode!=(local ? "Walking" : "Driving")) return null;
            object wear=local ? s.exposure : s.partnerExposure;
            object palette=Live.Get(wear,"model");
            if (Live.Get(wear,"frame") is not int stamp || stamp!=frame ||
                Live.Get(wear,"player") is not int actor || actor!=rider ||
                Live.Get(wear,"eye") is not bool eye || Live.Get(wear,"Seated") is not false ||
                Live.Get(wear,"drawn") is not int draw || draw!=(eye ? 14 : 15) ||
                Live.Get(wear,"shadow") is not 15 || Live.Get(wear,"Water") is not WaterMotion water ||
                Live.Get(wear,"layers") is not Wear layers ||
                Live.Get(palette,"surface") is not Wear surface || surface!=layers ||
                Live.Get(palette,"ink") is not uint ink) return null;
            var actorMesh=s.people.Find(p=>p.owner==rider);
            var camera=Camera.main;
            if (camera==null || actorMesh is not {mesh:true,seated:false,drawnLayer:true,supported:true}) return null;
            bool Inside(object point)
            {
                if (point is not Vec p) return false;
                var uv=camera.WorldToViewportPoint(RoofTrial.V(p));
                return uv.z>camera.nearClipPlane && uv.z<camera.farClipPlane &&
                    uv.x is >.04f and <.96f && uv.y is >.04f and <.96f;
            }
            var witness=Live.Get(wear,"witness");
            if (ExposureWitness.Enabled && Live.Get(witness,"bound") is not (14 or 15)) return null;
            object spray=Live.Get(body,"spray");
            var rig=local ? s.swimmer : s.partnerSwimmer;
            if (Live.Get(rig,"player") is not int person || person!=rider || Live.Get(rig,"frame") is not int at ||
                at!=frame || Live.Get(rig,"mode") is not string waterName || waterName!=water.ToString()) return null;
            var f=new TerrainPictures.Frame
            {
                Tracking=tracking,Local=local,Eye=eye,Water=waterName,
                Spray=SprayTrial.Selected,Driving=Live.Get(spray,"Started") is true,
                Stopped=Live.Get(spray,"Released") is true && Live.Get(body,"speed") is <=.12f,
                Sight=Live.Get(spray,"clear") is true,
                Framed=actorMesh.visible && Inside(Live.Get(rig,"head")) &&
                    (water==WaterMotion.Swimming || Inside(Live.Get(rig,"hip"))),
                BootDeposit=layers.Boots.Mud+layers.Boots.Sand+layers.Boots.Snow,
                CoatWet=layers.Coat.Wetness
            };
            if (WeatherPair.Rain)
            {
                f.Rain=true;
                f.Sight=Live.Get(witness,"rainSight") is true && Live.Get(witness,"visible") is int seen &&
                    (seen&2)!=0 && Live.Get(wear,"sky") is { } sky && Live.Get(sky,"Rain") is true &&
                    Live.Get(sky,"Snow") is false && Live.Get(sky,"Sand") is false && Live.Get(sky,"Dust") is false;
            }
            // The bank pilot already parks in an exterior camera. Leave
            // every moving frame to the load and tyre measurement window.
            if (BankLoadTrial.Enabled)
            {
                if (local || !f.Framed || Live.Get(s.bankLoad,"test") is not string stance ||
                    Live.Get(s.bankLoad,"pressed") is not true || Live.Get(s.bankLoad,"cut") is not true ||
                    Live.Get(s.bankLoad,"peak") is not (>=1f and <10f) ||
                    Live.Get(body,"speed") is not (>=0f and <.10f) ||
                    Live.Get(s.riderLoad,"owner") is not true || Live.Get(s.riderLoad,"frame") is not int step || step!=frame ||
                    Live.Get(s.riderLoad,"riders") is not System.Collections.Generic.List<object> { Count:1 } riders ||
                    Live.Get(riders[0],"player") is not int bearing || bearing!=rider) return null;
                bool ClearBoot(string key)
                {
                    if (Live.Get(rig,key) is not Vec boot || !Inside(boot)) return false;
                    var from=camera.transform.position;
                    var delta=RoofTrial.V(boot)+Vector3.up*.075f-from;
                    return delta.magnitude>.1f && !Physics.Raycast(from,delta.normalized,delta.magnitude-.025f,
                        ~(1<<2),QueryTriggerInteraction.Ignore);
                }
                f.Bank=stance;
                f.Stopped=true;
                f.Supported=Live.Get(riders[0],"feet") is true && Live.Get(riders[0],"result")!=null &&
                    Live.Get(body,"attached") is true && Live.Get(body,"resolved") is true &&
                    Live.Get(body,"measured") is true && Live.Get(body,"crouched") is false;
                f.Sight=f.Supported && ClearBoot("soleL") && ClearBoot("soleR");
            }
            if (swim && water!=WaterMotion.Dry)
            {
                if (Live.Get(body,"measured") is not true || Live.Get(body,"water") is not float level ||
                    camera.transform.position.y<=level || Live.Get(rig,"Immersion") is not float depth ||
                    Live.Get(rig,"weight") is not float weight || Live.Get(rig,"treading") is not bool tread) return null;
                f.Immersion=depth;
                f.FloatWeight=weight;
                f.Treading=tread;
                f.Moving=Live.Get(body,"speed") is >.1f && (!eye ||
                    Inside(Live.Get(rig,"wristL")) || Inside(Live.Get(rig,"wristR")));
            }
            if (ImpactTrial.Enabled)
            {
                if (Live.Get(s.joints,"frame") is not int measured || measured!=frame ||
                    Live.Get(s.joints,"player") is not int id || id!=rider ||
                    Live.Get(s.joints,"photo") is not TerrainPictures.Flight pose ||
                    Live.Get(s.impact,"id") is not uint flight || Live.Get(s.impact,"launches") is not int launches ||
                    Live.Get(s.impact,"ends") is not int ends || !f.Match(pose,frame,rider,flight,launches,ends)) return null;
                if (f.Released)
                {
                    if (!tracking || !f.Framed || f.Eye || Live.Get(rig,"head") is not Vec head ||
                        Live.Get(rig,"hip") is not Vec hip || Live.Get(s.impact,"contact") is not FieldSurvey.Point contact)
                        return null;
                    f.HipAboveRelease=hip.Y-contact.y;
                    f.Sight=RagdollFrames.InSight(camera,head,hip);
                }
            }
            var stage=TerrainPhotos.Observe(f,Environment.TickCount64,file=>ScreenCapture.CaptureScreenshot(file));
            return stage==null ? null : new {stage, frame, rider, local, eye, ink,
                bootDeposit=f.BootDeposit, coatWet=f.CoatWet, sight=f.Sight, hipAboveRelease=f.HipAboveRelease,
                requested=true};
        }
        catch (Exception) { return null; }
    }
}
