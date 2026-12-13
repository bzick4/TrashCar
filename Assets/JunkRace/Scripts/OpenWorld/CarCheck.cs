#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.Linq;
using System.IO;
using System.Collections.Generic;
namespace JunkRace
{
    [InitializeOnLoad]
    static class CarCheck
    {
        const string flag="Temp/CarCheck.request";
        static double start;
        static int frames;
        internal static Dictionary<Material,Material> original=new();
        static CarCheck(){EditorApplication.update+=Tick;}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Seed(){
            if(!File.Exists(flag))return;
            var w=OpenWorldSave.Create("Preview");
            w.Seed=84733;
            GameSession.PrepareOpenWorld(w);
        }
        static void Tick(){
            if(File.Exists("Temp/CarRefresh") && !EditorApplication.isPlayingOrWillChangePlaymode){
                File.Delete("Temp/CarRefresh");
                AssetDatabase.Refresh(); return;
            }
            if(!File.Exists(flag) || EditorApplication.isUpdating || EditorApplication.isCompiling)return;
            var sc=SceneManager.GetActiveScene();
            if(sc.name!="JunkRaceOpenWorld")return;
            if(!EditorApplication.isPlayingOrWillChangePlaymode){
                if(sc.isDirty || EditorApplication.isPlaying || EditorApplication.isPaused || EditorUtility.scriptCompilationFailed)return;
                Debug.Log("JRCar starting");
                EditorApplication.EnterPlaymode();
                return;
            }
            if(!EditorApplication.isPlaying)return;
            if(start==0) start=EditorApplication.timeSinceStartup;
            if(EditorApplication.timeSinceStartup-start>100){Finish();return;}
            if(GameLoading.Active || !OpenWorldIsland.Active || OpenWorldEntry.MenuOpen || !Camera.main)return;
            if(++frames!=18)return;
            try{Shoot();}catch(System.Exception ex){Debug.LogException(ex);}finally{Finish();}
        }
        static void Finish(){File.Delete(flag); EditorApplication.ExitPlaymode();}
        static void Shoot(){
            var list=Object.FindObjectsByType<Part>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(p=>p.gameObject.scene.name=="JunkRaceOpenWorld").ToList();
            var pos=OpenWorldIsland.Active.Layout.MainYardOrigin+new Vector3(6,.7f,16);
            Part Take(string n){
                var p=list.FirstOrDefault(a=>a.DisplayName==n && !a.MountedOn);
                if(!p)return null;
                list.Remove(p);
                p.gameObject.SetActive(true);
                p.Reveal(pos,Quaternion.identity,Vector3.zero);
                p.transform.SetPositionAndRotation(pos,Quaternion.identity);
                return p;
            }
            var frame=(ChassisFrame)Take("Рама");
            var tub=Take("Ванна");
            tub.transform.position=pos+frame.ConfigFor(tub).bodyOffset;
            Debug.Log("JRCar Install "+frame.TryInstall(tub,frame.Vehicle)+" mats "+original.Count);
            foreach(var ap in frame.Points.Where(a=>a.Slot==SlotType.Wheel && a.gameObject.activeSelf))
                Debug.Log("JRCar tire "+frame.Vehicle.Attach(Take("Колесо квадроцикла"),ap));
            foreach(var ap in tub.Points.Where(a=>a.gameObject.activeSelf && (a.Slot==SlotType.Steering || a.Slot==SlotType.Seat)))
                {
                    var item=Take(ap.Slot==SlotType.Steering?"Руль":"Автокресло");
                    if(item)frame.Vehicle.Attach(item,ap);
                }
            Physics.SyncTransforms();
            var cam=new GameObject("Inspect").AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.enabled=false;
            cam.fieldOfView=37;
            var data=cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing=true;data.requiresDepthTexture=true;
            var rt=RenderTexture.GetTemporary(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var prev=RenderTexture.active;
            var img=new Texture2D(1920,1080,TextureFormat.RGB24,false);
            void Snap(string name,Vector3 offset){
                cam.aspect=16f/9f;
                cam.transform.SetPositionAndRotation(pos+offset,Quaternion.LookRotation(Vector3.up*.28f-offset));
                RenderPipeline.SubmitRenderRequest(cam,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});
                RenderTexture.active=rt; img.ReadPixels(new Rect(0,0,1920,1080),0,0);
                File.WriteAllBytes("Temp/Car"+name+".png",img.EncodeToPNG());RenderTexture.active=prev;
            }
            var eye=new Vector3(3.2f,1.92f,-4.6f);
            var mats=frame.GetComponentsInChildren<MeshRenderer>().ToDictionary(r=>r,r=>r.sharedMaterials);
            foreach(var pair in mats){
                pair.Key.sharedMaterials=pair.Value.Select(m=>m && original.TryGetValue(m,out var old)?old:m).ToArray();
                Debug.Log("JRCar model "+pair.Key.name+" "+pair.Key.localBounds+" "+string.Join(",",pair.Value.Select(m=>m?m.name:"?")));
            }
            Snap("Before",eye);
            foreach(var pair in mats)pair.Key.sharedMaterials=pair.Value;
            Snap("After",eye);
            Snap("Rear",new Vector3(-1.0f,1.6f,-4.8f));
            RenderTexture.ReleaseTemporary(rt);
            Debug.Log("JRCar done");
        }
    }
}
#endif
