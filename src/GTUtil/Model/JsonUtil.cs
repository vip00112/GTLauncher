using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GTUtil
{
    public static class JsonUtil
    {
        public static string FromProperties(Dictionary<string, object> properties)
        {
            try
            {
                return JsonConvert.SerializeObject(properties, Formatting.Indented);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
            return null;
        }

        /// <summary>
        /// 속성을 JSON으로 직렬화해 파일에 원자적으로 저장한다.
        /// 직렬화에 실패하면(빈 결과) 기존 파일을 덮어쓰지 않아 데이터 소실을 방지한다.
        /// 임시 파일에 먼저 기록한 뒤 교체하여 쓰기 도중 중단 시에도 원본이 손상되지 않는다.
        /// </summary>
        public static bool SaveToFile(string path, Dictionary<string, object> properties)
        {
            try
            {
                string json = JsonConvert.SerializeObject(properties, Formatting.Indented);
                if (string.IsNullOrWhiteSpace(json)) return false;

                string tempPath = path + ".tmp";
                File.WriteAllText(tempPath, json);

                if (File.Exists(path))
                {
                    // 직전 버전을 .bak으로 남겨 잘못 저장된 경우에도 되돌릴 수 있게 한다.
                    File.Replace(tempPath, path, path + ".bak");
                }
                else
                {
                    File.Move(tempPath, path);
                }
                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e);
                return false;
            }
        }

        /// <summary>
        /// 설정 파일을 읽는다. 파일이 없으면 null을 반환하고 failed는 false이다.
        /// 파일이 있는데 읽거나 해석하지 못하면 failed가 true가 되며, 원본은 별도 파일로 보존한다.
        /// </summary>
        public static Dictionary<string, object> LoadFromFile(string path, out bool failed)
        {
            failed = false;
            if (!File.Exists(path)) return null;

            // 백업/동기화 프로그램이 잠시 잠근 경우를 위해 짧게 재시도한다.
            string json = null;
            for (int i = 0; i < 5 && json == null; i++)
            {
                try
                {
                    json = File.ReadAllText(path);
                }
                catch (Exception e)
                {
                    if (i == 4) Logger.Error(e);
                    else System.Threading.Thread.Sleep(200);
                }
            }

            var properties = (json != null) ? FromJson(json) : null;
            if (properties != null) return properties;

            failed = true;
            try
            {
                // 같은 손상 파일을 실행할 때마다 다시 복사하지 않는다. (File.Copy는 수정 시각을 유지한다)
                var source = new FileInfo(path);
                bool isKept = source.Directory.GetFiles(source.Name + ".broken-*")
                                              .Any(o => o.Length == source.Length && o.LastWriteTimeUtc == source.LastWriteTimeUtc);
                if (!isKept) source.CopyTo(path + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
            return null;
        }

        public static Dictionary<string, object> FromJson(string json)
        {
            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
            return null;
        }

        public static List<Dictionary<string, object>> FromJArray(object propertiesList)
        {
            try
            {
                if (propertiesList == null) return null;

                var array = propertiesList as JArray;
                if (array == null) return null;
                return array.ToObject<List<Dictionary<string, object>>>();
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
            return null;
        }

        public static T GetValue<T>(Dictionary<string, object> properties, string key)
        {
            if (properties == null) return default(T);
            if (!properties.ContainsKey(key)) return default(T);

            try
            {
                var value = properties[key];
                if (typeof(T).IsEnum)
                {
                    return (T) Enum.Parse(typeof(T), value as string);
                }

                if (value == null) return default(T);
                if (value is T) return (T) value;

                // 9와 9.0처럼 숫자 표기만 다른 경우를 허용한다.
                return (T) Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
            return default(T);
        }

    }
}
