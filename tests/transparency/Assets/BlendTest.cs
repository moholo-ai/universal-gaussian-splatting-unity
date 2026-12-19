// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using Moholo.UniversalGaussianSplatting;
public sealed class BlendTest : MonoBehaviour
{
    public GaussianSplatAsset knot;
    UniversalGaussianRenderer splats;
    Camera eye;
    RenderTexture target;
    string dir;
    int errors;
    Transform Panel(string name, Color color, int queue, Vector3 pos, Vector3 angles)
    {
        var t=GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
        t.name=name;
        t.position=pos;
        t.eulerAngles=angles;
        t.localScale=new Vector3(3.7f,2.4f,1);
        t.GetComponent<Renderer>().sharedMaterial=new Material(Resources.Load<Shader>("Panel")){color=color,renderQueue=queue};
        return t;
    }
    IEnumerator Shot(string name,int offset,params Transform[] surfaces)
    {
        splats.transparencySurfaces=surfaces;
        splats.renderQueueOffset=offset;
        yield return null;yield return null;yield return new WaitForEndOfFrame();
        var prev=RenderTexture.active;
        RenderTexture.active=target;
        var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
        tex.Apply();
        RenderTexture.active=prev;
        File.WriteAllBytes(Path.Combine(dir,name+".png"),tex.EncodeToPNG());
        Debug.Log($"BLEND {name} view={splats.ViewPassActive} offscreen={splats.OffscreenActive} draws={splats.SubmitCount} color={tex.GetPixel(320,256)}");
        Destroy(tex);
    }
    IEnumerator Start()
    {
        Application.logMessageReceived+=(s,trace,t)=>{if(t==LogType.Error||t==LogType.Exception||t==LogType.Assert)errors++;};
        QualitySettings.antiAliasing=0;QualitySettings.vSyncCount=0;
        dir=Path.Combine(Application.dataPath,"../captures");
        Directory.CreateDirectory(dir);
        eye=new GameObject("Camera").AddComponent<Camera>();
        Debug.Log("BLEND DEVICE "+SystemInfo.graphicsDeviceType+" pipeline="+(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline==null?"BuiltIn":UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.GetType().Name));
        eye.clearFlags=CameraClearFlags.SolidColor;
        eye.backgroundColor=new Color(.04f,.04f,.05f,1);
        eye.nearClipPlane=.05f;eye.farClipPlane=50;eye.fieldOfView=50;
        eye.allowHDR=false;eye.allowMSAA=false;
        target=new RenderTexture(800,512,24,RenderTextureFormat.ARGB32);
        target.Create();eye.targetTexture=target;
        splats=new GameObject("Cloud").AddComponent<UniversalGaussianRenderer>();
        splats.transform.position=new Vector3(0,0,4);
        splats.viewPassMinGaussians=0;
        var f=new GaussianFrame(1,0);
        f.Opacities[0]=.97f;f.Rotations[3]=1;
        for(int j=0;j<3;j++){f.ShDc[j]=(j==0?.5f:-.5f)/GaussianFrame.ShC0;f.Scales[j]=.78f;}
        splats.SetData(f);
        var front=Panel("Glass",new Color(.05f,.32f,1,.63f),3000,new Vector3(0,.37f,4),new Vector3(0,38,0));
        foreach(bool view in new[]{false,true})
        {
            splats.viewPass=view;
            string s=view?"view":"vertex";
            yield return Shot(s+"-early",-2);
            yield return Shot(s+"-late",2);
            yield return Shot(s+"-split",0,front);
            yield return Shot(s+"-repeat",0,front);
        }
        front.eulerAngles=Vector3.zero;front.position=new Vector3(.3f,0,4.5f);
        var second=Panel("Second",new Color(.1f,1,.16f,.45f),3010,new Vector3(-.45f,0,3.5f),Vector3.zero);
        yield return Shot("two-mid",5);
        yield return Shot("two-split",0,second,front);
        front.gameObject.SetActive(false);second.gameObject.SetActive(false);
        var go=new GameObject("Canvas",typeof(RectTransform),typeof(Canvas));
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=eye;
        var rt=(RectTransform)go.transform;rt.position=new Vector3(0,.37f,4);
        rt.localScale=Vector3.one*.01f;rt.eulerAngles=new Vector3(0,38,0);rt.sizeDelta=new Vector2(370,240);
        var image=new GameObject("UI",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(rt,false);image.rectTransform.sizeDelta=rt.sizeDelta;image.color=new Color(.2f,.9f,.5f,.68f);
        yield return Shot("ui-early",-2);
        yield return Shot("ui-late",2);
        yield return Shot("ui-split",0,image.transform);
        go.SetActive(false);
        var ps=new GameObject("Billboards").AddComponent<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main=ps.main;main.simulationSpace=ParticleSystemSimulationSpace.World;
        var pr=ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial=new Material(Resources.Load<Shader>("Panel")){color=new Color(.7f,.18f,.95f,.68f),renderQueue=3000};
        pr.alignment=ParticleSystemRenderSpace.View;
        ps.Emit(new ParticleSystem.EmitParams{position=new Vector3(-.86f,.2f,4.5f),startLifetime=80,startSize=1.44f,velocity=Vector3.zero},1);
        ps.Emit(new ParticleSystem.EmitParams{position=new Vector3(.86f,.2f,3.5f),startLifetime=80,startSize=1.44f,velocity=Vector3.zero},1);
        ps.Pause();
        yield return Shot("particles-early",-2);
        yield return Shot("particles-late",2);
        yield return Shot("particles-split",0,ps.transform);
        ps.gameObject.SetActive(false);
        front.gameObject.SetActive(true);
        front.position=new Vector3(0,.37f,4);front.eulerAngles=new Vector3(0,38,0);
        splats.viewPass=false;splats.sortMode=SplatSortMode.CpuCounting;
        yield return Shot("cpu-split",0,front);
        splats.target=SplatTargetMode.Offscreen;
        yield return Shot("normal",0);
        yield return Shot("override",0,front);
        yield return Shot("offscreen",0);
        splats.target=SplatTargetMode.Direct;
        eye.orthographic=true;eye.orthographicSize=1.9f;
        yield return Shot("ortho-early",-2);
        yield return Shot("ortho-late",2);
        yield return Shot("ortho-split",0,front);
        eye.orthographic=false;
        var wall=Panel("Wall",new Color(.75f,.64f,.13f,1),2000,new Vector3(0,0,2),Vector3.zero);
        wall.localScale=new Vector3(.25f,.65f,1);
        wall.GetComponent<Renderer>().sharedMaterial=new Material(Resources.Load<Shader>("Wall"));
        yield return Shot("wall",0,front);
        wall.gameObject.SetActive(false);
        splats.target=SplatTargetMode.Auto;
        splats.viewPass=true;
        splats.sortMode=SplatSortMode.Auto;
        using(var src=SplatLoaderRegistry.Open(knot.FileName,knot.Data))splats.SetData(src.OpenFrame(0));
        front.eulerAngles=new Vector3(0,33,0);
        front.position=new Vector3(0,0,4);
        front.localScale=new Vector3(2.2f,3,1);
        yield return Shot("knot-early",-2);
        yield return Shot("knot-late",2);
        yield return Shot("knot-split",0,front);
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"-movie")>=0)
        {
            for(int k=0;k<60;k++){
                float a=k*2*Mathf.PI/60;
                front.position=new Vector3(.35f*Mathf.Sin(a),0,4+.96f*Mathf.Cos(a));
                front.eulerAngles=new Vector3(0,20+30*Mathf.Sin(a),0);
                yield return Shot("motion-"+k,0,front);
            }
        }
        Debug.Log("BLEND DONE errors="+errors);
        Application.Quit(errors);
    }
}
