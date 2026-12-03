using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Lumen
{
    /// <summary>
    /// 진행 저장. 방 번호 대신 방 ID(기본값 = 방 이름)로 기록해서,
    /// levels.txt에 방을 넣거나 빼거나 순서를 바꿔도 세이브가 엉뚱한 방을 가리키지 않는다.
    /// persistentDataPath/save.json 에 저장한다 (임시 파일에 쓴 뒤 교체 → 쓰다가 꺼져도 이전 세이브가 남는다).
    /// </summary>
    [Serializable]
    public class SaveData
    {
        public int version = 2;
        public string current = "";                          // 이어하기 할 방 ID
        public List<string> cleared = new List<string>();    // 푼 방
        public List<string> unlocked = new List<string>();   // 들어가 본 방 / 챕터 건너뛰기로 연 방
        public List<string> hintRooms = new List<string>();  // 힌트를 본 방 (엔딩 통계)
        public bool seenIntro;                               // 첫 실행 안내를 봤는가
        public float totalTime;

        [NonSerialized] HashSet<string> clearedSet, unlockedSet;

        static string PathFile => Path.Combine(Application.persistentDataPath, "save.json");

        // 옛 방식 (방 번호, PlayerPrefs)
        const string LegacyRoomKey = "lumen.room";
        const string LegacyMaxKey = "lumen.max";

        public bool Exists => !string.IsNullOrEmpty(current);
        public bool IsCleared(string id) => Cleared.Contains(id);
        public bool IsUnlocked(string id) => Unlocked.Contains(id) || Cleared.Contains(id);

        HashSet<string> Cleared => clearedSet ??= new HashSet<string>(cleared);
        HashSet<string> Unlocked => unlockedSet ??= new HashSet<string>(unlocked);

        public void MarkCleared(string id)
        {
            if (Cleared.Add(id)) cleared.Add(id);
        }

        public void Unlock(string id)
        {
            if (Unlocked.Add(id)) unlocked.Add(id);
        }

        public void ResetProgressPointer() => current = "";

        public void MarkHint(string id)
        {
            if (!hintRooms.Contains(id)) hintRooms.Add(id);
        }

        public int ClearedCount(List<LevelData> levels)
        {
            int n = 0;
            foreach (var l in levels) if (IsCleared(l.id)) n++;
            return n;
        }

        public static SaveData Load(List<LevelData> levels)
        {
            SaveData d = null;
            try
            {
                if (File.Exists(PathFile)) d = JsonUtility.FromJson<SaveData>(File.ReadAllText(PathFile));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LUMEN] 세이브를 읽지 못했습니다. 새로 시작합니다: " + e.Message);
                d = null;
            }

            if (d == null)
            {
                d = new SaveData();
                d.MigrateLegacy(levels);
            }
            d.cleared ??= new List<string>();
            d.unlocked ??= new List<string>();
            d.hintRooms ??= new List<string>();
            d.clearedSet = d.unlockedSet = null;

            // 지금 levels.txt에 없는 방을 가리키면 (방이 삭제됨) 이어하기 위치를 비운다
            if (d.Exists && levels.FindIndex(l => l.id == d.current) < 0) d.current = "";
            return d;
        }

        /// <summary>방 번호로 저장하던 예전 세이브를 옮긴다 (번호는 지금 방 목록 기준으로 해석).</summary>
        void MigrateLegacy(List<LevelData> levels)
        {
            if (!PlayerPrefs.HasKey(LegacyRoomKey) && !PlayerPrefs.HasKey(LegacyMaxKey)) return;
            int n = levels.Count;
            if (n > 0)
            {
                int room = Mathf.Clamp(PlayerPrefs.GetInt(LegacyRoomKey, 0), 0, n - 1);
                int max = Mathf.Clamp(PlayerPrefs.GetInt(LegacyMaxKey, 0), 0, n - 1);
                for (int i = 0; i <= max; i++) Unlock(levels[i].id);
                for (int i = 0; i < max; i++) MarkCleared(levels[i].id);
                if (PlayerPrefs.HasKey(LegacyRoomKey)) current = levels[room].id;
            }
            PlayerPrefs.DeleteKey(LegacyRoomKey);
            PlayerPrefs.DeleteKey(LegacyMaxKey);
            PlayerPrefs.Save();
            Write();
        }

        public void Write()
        {
            try
            {
                string tmp = PathFile + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(this, true));
                if (!File.Exists(PathFile)) { File.Move(tmp, PathFile); return; }
                try { File.Replace(tmp, PathFile, null); }
                catch (PlatformNotSupportedException) { File.Copy(tmp, PathFile, true); File.Delete(tmp); }
                catch (IOException) { File.Copy(tmp, PathFile, true); File.Delete(tmp); }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LUMEN] 세이브 저장 실패: " + e.Message);
            }
        }
    }
}
