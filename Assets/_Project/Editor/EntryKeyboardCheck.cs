using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
static class EntryKeyboardCheck
{
    const string Request = "Library/EntryKeyboardPending", Report = "Library/EntryKeyboardReport";
    const string Key = "EntryKeyboardCheck";
    static int phase;
    static float start, doorStart;
    static bool travel; static int sample;
    static MaskGateEntrance entrance;
    static CharacterController player;
    static Vector3 spawn, eyeLocal;
    static Keyboard keyboard;

    static EntryKeyboardCheck() => EditorApplication.update += Tick;

    static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating && File.Exists(Request))
            {
                File.Delete(Request);
                SessionState.SetBool(Key,true);
                EditorApplication.isPlaying=true;
            }
            return;
        }
        if (!SessionState.GetBool(Key,false)) return;
        if (EditorApplication.isPaused) EditorApplication.isPaused=false;
        try
        {
            if (phase == 0) { phase++; start=Time.time; SceneManager.LoadScene("Temple_XR"); return; }
            if (Time.time-start>26f) throw new Exception($"Timed out phase {phase}, player {player?.transform.position}");
            if (phase==1 && SceneManager.GetActiveScene().name=="Temple_XR")
            {
                if (!entrance)
                {
                    entrance=UnityEngine.Object.FindFirstObjectByType<MaskGateEntrance>();
                    player=GameObject.Find("XR Origin (Complete)").GetComponent<CharacterController>();
                    player.enabled=false;
                    player.transform.SetPositionAndRotation(entrance.transform.TransformPoint(new Vector3(0,.055f,-.76f)),entrance.transform.rotation);
                    player.enabled=true;
                    Physics.SyncTransforms();
                    doorStart=Time.time;
                }
                var angle=entrance.GetComponent<PushGate>().OpenAngle;
                if (Time.time-doorStart < .30f && angle > 23) throw new Exception($"Door jumped to {angle} degrees.");
                if (angle >= 75)
                {
                    if (Time.time-doorStart < 1.15f) throw new Exception("Door opened too fast.");
                    
                    travel=true;
                }
                if (travel) player.Move((entrance.transform.forward*1.4f+Vector3.down*.6f)*Time.deltaTime);
                return;
            }
            if (phase==1 && SceneManager.GetActiveScene().name=="MaskTrial_L01")
            {
                player=GameObject.Find("XR Origin (Complete)").GetComponent<CharacterController>();
                EditorApplication.ExecuteMenuItem("Window/General/Game");
                start=Time.time;phase=2;
            }
            if (phase==2 && Time.time-start>.75f)
            {
                var eye=Camera.main;
                if (Camera.allCameras.Length != 1 || eye==null || !eye.transform.IsChildOf(player.transform) || eye.transform.position.x > -30f ||
                    Vector3.Dot(eye.transform.forward,Vector3.right)<.85f || eye.transform.position.y-player.transform.position.y < 1.25f)
                    throw new Exception($"Wrong live camera: {eye?.name}, {eye?.transform.position}, direction {eye?.transform.forward}, player {player.transform.position}");
                eyeLocal=player.transform.InverseTransformPoint(eye.transform.position);
                spawn=player.transform.position;
                File.WriteAllText(Report, string.Join(" | ", Camera.allCameras.Select(c=>$"{c.name} {c.transform.position} FOV {c.fieldOfView} depth {c.depth}")));

                keyboard=Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                start=Time.time;phase=3;
                return;
            }
            if (phase==3)
            {
                if (Time.time-start<.25f) return;
                if (Time.time-start > sample && sample++ >= 0) File.AppendAllText(Report, $"\n{Time.time-start:F2} {player.transform.position} facing {Camera.main.transform.forward} key {Keyboard.current?.wKey.isPressed} focus {Application.isFocused}");
                if (Time.time-start<9.6f){ InputSystem.QueueStateEvent(keyboard,new KeyboardState(UnityEngine.InputSystem.Key.W)); return; }
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                var cameraLocal=player.transform.InverseTransformPoint(Camera.main.transform.position);
                var distance=player.transform.position.x-spawn.x;
                if(distance<10f || player.transform.position.y - spawn.y < .65f || Vector3.Distance(cameraLocal,eyeLocal)>.18f)
                    throw new Exception($"W did not move the capsule correctly. Distance {distance:F2}, position {player.transform.position}, heading {Camera.main.transform.forward}, head delta {(cameraLocal-eyeLocal)}");
                File.AppendAllText(Report, $"\nPASS: gradual door opening and actual portal transfer. Game camera spawn {spawn}; W moved the player capsule {distance:F2}m without moving the head independently.");
                phase=4; start=Time.time;
                return;
            }
            if (phase==4)
            {
                if(player.transform.position.x > -30.4f && Time.time-start<13f)
                {
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(UnityEngine.InputSystem.Key.S));
                    return;
                }
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                if (player.transform.position.x > -30.4f || Mathf.Abs(player.transform.position.y-spawn.y)>.3f)
                    throw new Exception($"S could not return down the steps: {player.transform.position}.");
                File.AppendAllText(Report, $"\nPASS: S returned down the steps to {player.transform.position}. Game view left running.");
                SessionState.SetBool(Key,false);
            }
        }
        catch(Exception e){ Finish(e.ToString()); }
    }

    static void Finish(string result)
    {
        if(keyboard!=null) InputSystem.QueueStateEvent(keyboard,new KeyboardState());
        File.AppendAllText(Report,"\n"+result);
        SessionState.SetBool(Key,false);
        EditorApplication.isPlaying=false;
    }
}

