using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// Thai letters to Lao: Thai words become the word Lao people say (อะไร → ຫຍັງ), and Lao typed with Thai letters
    /// (เฮ็ดหยัง) or words both languages share (กิน, โรงเรียน) are respelled in Lao. Words come from <see cref="Table"/>;
    /// everything else is read syllable by syllable, all likely Lao spellings are made, and the real Lao word wins.
    /// No WPF or Win32 here: the Mac keyboard links this file too.
    /// </summary>
    internal sealed class ThaiLao
    {
        readonly Karaoke k;
        public ThaiLao(Karaoke karaoke) { k = karaoke; }

        public static bool IsThai(char c) { return c >= 'ก' && c <= '๛'; }

        /// <summary>
        /// Thai words that Lao says differently (or spells in its own way): "thai=ລາວ|other". The first is the usual one.
        /// Words that only change letters (ไป → ໄປ) don't belong here.
        /// </summary>
        static readonly Dictionary<string, string[]> Table = BuildTable(new[]
        {
            // yes, no, asking
            "ไม่=ບໍ່", "ไม่ใช่=ບໍ່ແມ່ນ", "ใช่=ແມ່ນ", "ใช่ไหม=ແມ່ນບໍ", "ใช่มั้ย=ແມ່ນບໍ", "ไหม=ບໍ", "มั้ย=ບໍ", "มั๊ย=ບໍ", "หรือเปล่า=ຫຼືບໍ່", "หรือไม่=ຫຼືບໍ່", "รึเปล่า=ຫຼືບໍ່",
            "อะไร=ຫຍັງ", "ทำไม=ເປັນຫຍັງ", "ไหน=ໃສ", "ที่ไหน=ຢູ່ໃສ|ບ່ອນໃດ", "อยู่ไหน=ຢູ່ໃສ", "อยู่ที่ไหน=ຢູ່ໃສ", "ไปไหน=ໄປໃສ", "ใคร=ໃຜ",
            "เท่าไหร่=ເທົ່າໃດ", "เท่าไร=ເທົ່າໃດ", "เมื่อไหร่=ເມື່ອໃດ|ຍາມໃດ", "เมื่อไร=ເມື່ອໃດ|ຍາມໃດ", "กี่=ຈັກ", "กี่โมง=ຈັກໂມງ",
            "ยังไง=ແນວໃດ", "อย่างไร=ແນວໃດ", "เป็นไง=ເປັນແນວໃດ", "เป็นยังไง=ເປັນແນວໃດ", "เป็นอะไร=ເປັນຫຍັງ", "ไม่เป็นไร=ບໍ່ເປັນຫຍັງ", "อันไหน=ອັນໃດ",
            // polite words, greetings
            "ครับ=ເຈົ້າ|ໂດຍ", "ค่ะ=ເຈົ້າ", "คะ=ເຈົ້າ", "ครับผม=ໂດຍ", "สวัสดี=ສະບາຍດີ", "หวัดดี=ສະບາຍດີ", "ขอบคุณ=ຂອບໃຈ", "ขอบคุณมาก=ຂອບໃຈຫຼາຍໆ",
            "นะ=ເດີ|ນະ", "ลาก่อน=ລາກ່ອນ", "โชคดี=ໂຊກດີ", "ยินดีต้อนรับ=ຍິນດີຕ້ອນຮັບ",
            // people
            "ผม=ຂ້ອຍ|ຜົມ", "ฉัน=ຂ້ອຍ", "ดิฉัน=ຂ້ອຍ", "คุณ=ເຈົ້າ|ທ່ານ", "เธอ=ເຈົ້າ|ລາວ", "เขา=ລາວ|ເຂົາ", "พวกเขา=ພວກເຂົາ|ເຂົາເຈົ້າ", "เรา=ເຮົາ|ພວກເຮົາ",
            "เพื่อน=ໝູ່|ເພື່ອນ", "พี่ชาย=ອ້າຍ", "พี่สาว=ເອື້ອຍ", "ผู้หญิง=ຜູ້ຍິງ|ແມ່ຍິງ", "หมอ=ໝໍ|ທ່ານໝໍ", "ตำรวจ=ຕຳຫຼວດ",
            // everyday verbs
            "ดู=ເບິ່ງ", "มอง=ເບິ່ງ", "พูด=ເວົ້າ", "คุย=ລົມ|ລົມກັນ", "เล่น=ຫຼິ້ນ", "ทำ=ເຮັດ", "ทำอะไร=ເຮັດຫຍັງ", "ทำงาน=ເຮັດວຽກ", "งาน=ວຽກ|ງານ", "ชอบ=ມັກ", "ถึง=ຮອດ|ເຖິງ",
            "คิดถึง=ຄິດຮອດ|ຄິດເຖິງ", "เดิน=ຍ່າງ|ເດີນ", "วิ่ง=ແລ່ນ", "กลัว=ຢ້ານ", "โกรธ=ໃຈຮ້າຍ|ຄຽດ", "ร้องไห้=ຮ້ອງໄຫ້|ໄຫ້", "หา=ຫາ|ຊອກຫາ", "รอ=ຖ້າ|ລໍຖ້າ", "เรียก=ເອີ້ນ|ຮຽກ", "ลด=ຫຼຸດ", "ตรวจ=ກວດ", "ทำให้=ເຮັດໃຫ້", "ใส่=ໃສ່", "ล้อเล่น=ເວົ້າຫຼິ້ນ",
            // how things are
            "อร่อย=ແຊບ", "สวย=ງາມ", "มาก=ຫຼາຍ", "เยอะ=ຫຼາຍ", "มากๆ=ຫຼາຍໆ", "นิดหน่อย=ໜ້ອຍໜຶ່ງ", "น้อย=ໜ້ອຍ|ນ້ອຍ", "เล็ก=ນ້ອຍ", "จริง=ແທ້|ຈິງ", "จริงๆ=ແທ້ໆ|ຈິງໆ",
            "เหนื่อย=ເມື່ອຍ", "เร็ว=ໄວ", "สนุก=ມ່ວນ", "เหมือน=ຄື|ເໝືອນ", "เหมือนกัน=ຄືກັນ", "แค่=ພຽງແຕ່|ແຄ່",
            // time
            "วันนี้=ມື້ນີ້", "พรุ่งนี้=ມື້ອື່ນ", "มะรืน=ມື້ຮື", "เมื่อวาน=ມື້ວານ", "เมื่อวานนี้=ມື້ວານນີ້", "เมื่อคืน=ມື້ຄືນ", "ตอนนี้=ຕອນນີ້|ດຽວນີ້", "เดี๋ยวนี้=ດຽວນີ້", "เดี๋ยว=ດຽວ", "เมื่อกี้=ຫວ່າງກີ້",
            // things and places
            "ข้าว=ເຂົ້າ", "น้ำแข็ง=ນ້ຳກ້ອນ", "หนังสือ=ປຶ້ມ|ໜັງສື", "โรงพยาบาล=ໂຮງໝໍ", "โรงเรียน=ໂຮງຮຽນ", "ถนน=ຖະໜົນ|ທາງ", "ตลาด=ຕະຫຼາດ", "โทรศัพท์=ໂທລະສັບ", "ร้าน=ຮ້ານ",
            "รถ=ລົດ", "รัก=ຮັກ", "รับ=ຮັບ", "ร่วม=ຮ່ວມ", "ถูก=ຖືກ", "แรก=ແຮກ|ທຳອິດ", "หญิง=ຍິງ", "โรค=ພະຍາດ|ໂລກ", "ภาพยนตร์=ຮູບເງົາ", "หนัง=ໜັງ", "ไทย=ໄທ", "คนไทย=ຄົນໄທ", "อังกฤษ=ອັງກິດ", "ภาษาอังกฤษ=ພາສາອັງກິດ", "โรงแรม=ໂຮງແຮມ", "กรุงเทพ=ບາງກອກ", "เวียงจันทน์=ວຽງຈັນ", "หลวงพระบาง=ຫຼວງພະບາງ", "ปากเซ=ປາກເຊ",
            "มกราคม=ມັງກອນ", "กุมภาพันธ์=ກຸມພາ", "มีนาคม=ມີນາ", "เมษายน=ເມສາ", "พฤษภาคม=ພຶດສະພາ", "มิถุนายน=ມິຖຸນາ", "กรกฎาคม=ກໍລະກົດ", "สิงหาคม=ສິງຫາ", "กันยายน=ກັນຍາ",
            "ตุลาคม=ຕຸລາ", "พฤศจิกายน=ພະຈິກ", "ธันวาคม=ທັນວາ", "พฤหัส=ພະຫັດ", "พฤหัสบดี=ພະຫັດ", "ฤดู=ລະດູ",
            // long words whose Lao spelling the letters don't give
            "สามารถ=ສາມາດ", "สำหรับ=ສຳລັບ", "พัฒนา=ພັດທະນາ", "กรรมการ=ກຳມະການ", "กิจกรรม=ກິດຈະກຳ", "วัฒนธรรม=ວັດທະນະທຳ", "สนับสนุน=ສະໜັບສະໜູນ", "ปกติ=ປົກກະຕິ", "ราชการ=ລາດຊະການ",
            "วิทยาศาสตร์=ວິທະຍາສາດ", "วิทยาลัย=ວິທະຍາໄລ", "พลัง=ພະລັງ", "ผลิต=ຜະລິດ", "มากกว่า=ຫຼາຍກວ່າ", "จนถึง=ຈົນຮອດ|ຈົນເຖິງ", "เสนอ=ສະເໜີ", "เสมอ=ສະເໝີ",
            "อายุ=ອາຍຸ", "ราช=ລາດ", "รัฐ=ລັດ", "รัชกาล=ລັດຊະການ", "ราม=ລາມ", "พระราชวัง=ພະລາຊະວັງ", "ศักราช=ສັກກະລາດ", "มติ=ມະຕິ", "สติ=ສະຕິ", "เพชร=ເພັດ", "เร่ง=ເລັ່ງ", "ฤดูกาล=ລະດູການ", "ฤทธิ์=ລິດ",
            "ชาติ=ຊາດ", "ธรรมชาติ=ທຳມະຊາດ", "หยุด=ຢຸດ", "มั่นใจ=ໝັ້ນໃຈ", "มั่นคง=ໝັ້ນຄົງ", "ประวัติ=ປະຫວັດ", "ประวัติศาสตร์=ປະຫວັດສາດ", "ประธานาธิบดี=ປະທານປະເທດ",
            "รัฐธรรมนูญ=ລັດຖະທຳມະນູນ", "อเมริกา=ອາເມລິກາ", "สหรัฐ=ສະຫະລັດ", "สหรัฐอเมริกา=ສະຫະລັດອາເມລິກາ", "ออสเตรเลีย=ອົດສະຕາລີ", "เยอรมัน=ເຢຍລະມັນ", "เยอรมนี=ເຢຍລະມັນ",
            "สัปดาห์=ອາທິດ|ສັບປະດາ", "สัญลักษณ์=ສັນຍາລັກ", "สงครามโลก=ສົງຄາມໂລກ", "ออนไลน์=ອອນລາຍ", "มาตรฐาน=ມາດຕະຖານ", "มัธยม=ມັດທະຍົມ", "มัธยมศึกษา=ມັດທະຍົມສຶກສາ", "อัตรา=ອັດຕາ",
            "ทฤษฎี=ທິດສະດີ", "เกียรติ=ກຽດ", "กรณี=ກໍລະນີ", "เมตร=ແມັດ", "กิโลเมตร=ກິໂລແມັດ", "เกษตร=ກະເສດ", "กษัตริย์=ກະສັດ", "ทุน=ທຶນ", "ลงทุน=ລົງທຶນ", "ล่าสุด=ຫຼ້າສຸດ", "ดังนี้=ດັ່ງນີ້",
            "ภรรยา=ເມຍ|ພັນລະຍາ", "ฆ่า=ຂ້າ", "ครึ่ง=ເຄິ່ງ", "เยี่ยม=ຢ້ຽມ", "เจอ=ເຈິ", "เค้า=ລາວ|ເຂົາ", "หน่อย=ແດ່|ໜ້ອຍ", "รวดเร็ว=ວ່ອງໄວ", "ความเร็ว=ຄວາມໄວ", "ทั้ง=ທັງ", "นี่=ນີ້", "ว่าไง=ວ່າແນວໃດ",
            // little words
            "ก็=ກໍ", "และ=ແລະ", "หรือ=ຫຼື", "โน้น=ພຸ້ນ", "ที่นี่=ຢູ່ນີ້|ບ່ອນນີ້", "ที่นั่น=ຢູ່ຫັ້ນ|ບ່ອນນັ້ນ", "แบบนี้=ແບບນີ້", "อย่างนี้=ແນວນີ້", "หนึ่ง=ໜຶ່ງ", "ยี่สิบ=ຊາວ",
            // Lao typed with Thai letters, where the letters alone don't say it
            "บ่=ບໍ່", "บ่อ=ບໍ່", "บอ=ບໍ", "บ้อ=ບໍ", "เด้อ=ເດີ", "เด้=ເດ້", "แม่นบ่=ແມ່ນບໍ່|ແມ່ນບໍ", "แซ่บ=ແຊບ", "เข้า=ເຂົ້າ", "มื้อนี้=ມື້ນີ້", "มื้ออื่น=ມື້ອື່ນ", "มื้อวาน=ມື້ວານ",
        });

        static Dictionary<string, string[]> BuildTable(string[] rows)
        {
            var d = new Dictionary<string, string[]>();
            foreach (string r in rows) { int i = r.IndexOf('='); d[r.Substring(0, i)] = r.Substring(i + 1).Split('|'); }
            return d;
        }

        /// <summary>One way to write a piece of the text, and how sure that is per letter (0 = only the letters changed).</summary>
        struct Option { public string Lao; public double Quality; }

        readonly Dictionary<string, List<Option>> cache = new Dictionary<string, List<Option>>();

        /// <summary>The Lao for Thai text, best first (spaces and other characters stay). Empty when there's no Thai in it.</summary>
        public List<string> Convert(string thai, int max) { bool sure; return Convert(thai, max, out sure); }

        /// <param name="sure">The end of the text is a word we know, not half a word or a guess from the letters.</param>
        public List<string> Convert(string thai, int max, out bool sure)
        {
            sure = false;
            var result = new List<string>();
            if (string.IsNullOrEmpty(thai) || !thai.Any(IsThai) || max < 1) return result;
            thai = thai.Replace("เเ", "แ").Replace("ํา", "ำ");
            // Everything before the last stretch of Thai is fixed; that stretch gives the other options.
            var head = new StringBuilder();
            var parts = Regex.Matches(thai, "[ก-๛]+|[^ก-๛]+").Cast<Match>().Select(m => m.Value).ToList();
            int last = parts.FindLastIndex(p => IsThai(p[0]));
            for (int i = 0; i < last; i++) { bool s; head.Append(IsThai(parts[i][0]) ? Run(parts[i], 1, out s)[0] : parts[i]); }
            string after = string.Concat(parts.Skip(last + 1));
            foreach (string w in Run(parts[last], max, out sure)) if (w.Length > 0) result.Add(head + w + after);
            return result;
        }

        /// <summary>
        /// What the bar offers while you type Thai letters: the text so far in Lao, its other options, and the Lao of the
        /// Thai words it may become (สวัส → ສະບາຍດີ). Half a word goes after those.
        /// </summary>
        public List<string> Suggest(string thai, Model model, int max)
        {
            string run = thai.Substring(thai.LastIndexOf(' ') + 1), before = thai.Substring(0, thai.Length - run.Length);
            int from;
            var completions = run.Length < 2 || model == null || model.Lex == null ? new List<string>()
                : LaoSuggest.RunCompletions(model, k, run, pos => new string[2], 4, null, out from).Select(w => before + run.Substring(0, from) + w).ToList();
            bool sure;
            var now = Convert(thai, 3, out sure);
            if (now.Count == 0) return now;
            var later = new List<string>();
            foreach (string c in completions)
            {
                bool s;
                var l = Convert(c, 1, out s);
                if (s && l.Count > 0) later.Add(l[0]);
            }
            return (sure ? now.Concat(later) : later.Take(2).Concat(now).Concat(later.Skip(2))).Distinct().Take(max).ToList();
        }

        /// <summary>An unbroken stretch of Thai: the best split into words, then the last word's other options.</summary>
        List<string> Run(string run, int max, out bool sure)
        {
            var b = Segmenter.Boundaries(run);
            // The splitter keeps "not" with its word (ไม่มี, ไม่รู้); Lao has its own "not" (ບໍ່ມີ).
            foreach (Match m in Regex.Matches(run, "ไม่(?=[เ-ไก-ฮ])")) { b.Add(m.Index); b.Add(m.Index + 3); }
            b.Add(run.Length);
            b = b.Distinct().OrderBy(x => x).ToList();
            int n = b.Count - 1;
            var score = new double[n + 1];
            var from = new int[n + 1];
            for (int j = 1; j <= n; j++)
            {
                score[j] = double.NegativeInfinity;
                // The splitter knows Thai, not Lao typed with Thai letters, so pieces may belong together.
                for (int i = Math.Max(0, j - 5); i < j; i++)
                {
                    string piece = run.Substring(b[i], b[j] - b[i]);
                    if (j - i > 3 && !Table.ContainsKey(piece)) continue;
                    var opts = Options(piece);
                    if (opts.Count == 0) continue;
                    double s = score[i] + opts[0].Quality * piece.Length - 0.6;
                    if (s > score[j]) { score[j] = s; from[j] = i; }
                }
            }
            var cuts = new List<int>();
            for (int j = n; j > 0; j = from[j]) cuts.Insert(0, from[j]);
            var head = new StringBuilder();
            for (int c = 0; c + 1 < cuts.Count; c++) head.Append(Options(run.Substring(b[cuts[c]], b[cuts[c + 1]] - b[cuts[c]]))[0].Lao);
            var end = Options(run.Substring(b[cuts[cuts.Count - 1]]));
            sure = end[0].Quality >= 1.5 || LaoSuggest.InThaiDictionary(run.Substring(b[cuts[cuts.Count - 1]]));
            // Made-up spellings are only worth showing when there's nothing real.
            return end.Where((o, i) => i == 0 || o.Quality >= 1.5).Take(max).Select(o => head + o.Lao).ToList();
        }

        List<Option> Options(string piece)
        {
            List<Option> list;
            lock (cache)
            {
                if (cache.TryGetValue(piece, out list)) return list;
                if (cache.Count > 4000) cache.Clear();
            }
            list = new List<Option>();
            string[] known;
            if (Table.TryGetValue(piece, out known))
                for (int i = 0; i < known.Length; i++) list.Add(new Option { Lao = known[i], Quality = 4 - i * 0.1 });
            if (piece.Length == 1) list.Add(new Option { Lao = Letter(piece[0]), Quality = 1 }); // just started: the letter itself
            foreach (var o in Respell(piece)) if (list.All(x => x.Lao != o.Lao)) list.Add(o);
            lock (cache) cache[piece] = list;
            return list;
        }

        // ---------- letter by letter ----------

        const string C = "[ก-ฮ]", T = "(?<t>[่้๊๋]?)";
        const string O = "(?<o>#)", One = C, Two = "ห[มนลรงยวญ]|อย|" + C + "[รลว]"; // one or two first letters: both are tried
        const string F = "(?<f>" + C + ")", End = "(?<x>(?<=[ตทด])[ิุ])?"; // ชาติ, เหตุ: the last vowel isn't read

        /// <summary>Thai syllable shapes and their Lao spellings: {o} first letters, {t} tone, {f} last letter.</summary>
        static readonly KeyValuePair<Regex, string[]>[] Shapes = new[]
        {
            Shape("เ" + O + "ี" + T + "ย" + F, "{o}{t}ຽ{f}"),
            Shape("เ" + O + "ี" + T + "ย", "ເ{o}{t}ຍ"),
            Shape("เ" + O + "ื" + T + "อ" + F, "ເ{o}ື{t}ອ{f}"),
            Shape("เ" + O + "ื" + T + "อ", "ເ{o}ື{t}ອ"),
            Shape("เ" + O + T + "าะ", "ເ{o}{t}າະ"),
            Shape("เ" + O + T + "า", "ເ{o}ົ{t}າ"),
            Shape("เ" + O + T + "อะ", "ເ{o}ິ{t}"),
            Shape("เ" + O + T + "อ" + F, "ເ{o}ີ{t}{f}"),
            Shape("เ" + O + T + "อ", "ເ{o}ີ{t}"),
            Shape("เ" + O + "ิ" + T + F, "ເ{o}ີ{t}{f}", "ເ{o}ິ{t}{f}"),
            Shape("เ" + O + T + "ย", "ເ{o}ີ{t}ຍ"),
            Shape("เ" + O + "็" + F, "ເ{o}ັ{f}"),
            Shape("เ" + O + T + F + End, "ເ{o}{t}{f}", "ເ{o}ັ{t}{f}"),
            Shape("แ" + O + "็" + F, "ແ{o}{f}", "ແ{o}ັ{f}"),
            Shape("แ" + O + T + F, "ແ{o}{t}{f}", "ແ{o}ັ{t}{f}"),
            Shape("โ" + O + T + F, "ໂ{o}{t}{f}"),
            Shape("เ" + O + T + "ะ", "ເ{o}{t}ະ"), Shape("แ" + O + T + "ะ", "ແ{o}{t}ະ"), Shape("โ" + O + T + "ะ", "ໂ{o}{t}ະ"),
            Shape("เ" + O + T, "ເ{o}{t}"), Shape("แ" + O + T, "ແ{o}{t}"), Shape("โ" + O + T, "ໂ{o}{t}"),
            Shape("ใ" + O + T, "ໃ{o}{t}"), Shape("ไ" + O + T + "ย?", "ໄ{o}{t}"),
            Shape(O + "ั" + T + "วะ?", "{o}ົ{t}ວ"),
            Shape(O + "ั" + T + "ย", "ໄ{o}{t}", "{o}ັ{t}ຍ"),
            Shape(O + "ั" + T + F + End, "{o}ັ{t}{f}"),
            Shape(O + T + "ำ", "{o}{t}ຳ"),
            Shape(O + T + "า" + F + End, "{o}{t}າ{f}"),
            Shape(O + T + "า", "{o}{t}າ"), Shape(O + T + "ะ", "{o}{t}ະ"),
            Shape(O + "ื" + T + "อ", "{o}ື{t}"),
            Shape(O + "(?<v>[ิีึืุู])" + T + F + End, "{o}{v}{t}{f}"),
            Shape(O + "(?<v>[ิีึืุู])" + T, "{o}{v}{t}"),
            Shape(O + T + "อ" + F, "{o}{t}ອ{f}"),
            Shape(O + T + "อ", "{o}ໍ{t}"),
            Shape(O + T + "ว" + F, "{o}{t}ວ{f}"),
            Shape(O + "็", "{o}ໍ"),
            Shape(O + "รรม", "{o}ຳ"), Shape(O + "รร" + F, "{o}ັ{f}"), Shape(O + "รร", "{o}ັນ"),
            Shape(O + "ร", "{o}ອນ"),
            Shape(O + T + F + End, "{o}ົ{t}{f}"),
            Shape("บริ", "ບໍລິ"), Shape("รัฐ(?=[เ-ไก-ฮ])", "ລັດຖະ"),
            Shape("(?<o>" + C + ")", "{o}ະ"),
        }.SelectMany(x => x).ToArray();

        static KeyValuePair<Regex, string[]>[] Shape(string pattern, params string[] lao)
        {
            return new[] { Two, One }.Select(o => new KeyValuePair<Regex, string[]>(
                new Regex("\\G" + pattern.Replace("#", o), RegexOptions.CultureInvariant), lao)).ToArray();
        }

        static readonly Dictionary<char, string> First = Letters(
            "กກ ขຂ ฃຂ คຄ ฅຄ ฆຄ งງ จຈ ฉສ ชຊ ซຊ ฌຊ ญຍ ฎດ ฏຕ ฐຖ ฑທ ฒທ ณນ ดດ ตຕ ถຖ ทທ ธທ นນ บບ ปປ ผຜ ฝຝ พພ ฟຟ ภພ มມ ยຍຢ รຮລຣ ลລ วວ ศສ ษສ สສ หຫ ฬລ อອ ฮຮ");
        static readonly Dictionary<char, string> Last = Letters(
            "กກ ขກ คກ ฆກ งງ จດ ชດ ซດ ฌດ ฎດ ฏດ ฐດ ฑດ ฒດ ดດ ตດ ถດ ทດ ธດ ศດ ษດ สດ ญນ ณນ นນ รນ ลນ ฬນ บບ ปບ พບ ฟບ ภບ มມ ยຍ วວ");
        static readonly Dictionary<char, string> Marks = Letters("ะະ ัັ าາ ำຳ ิິ ีີ ึຶ ืື ุຸ ูູ เເ แແ โໂ ใໃ ไໄ ่່ ้້ ๊໊ ๋໋ ็ັ ๆໆ ฯຯ ๐໐ ๑໑ ๒໒ ๓໓ ๔໔ ๕໕ ๖໖ ๗໗ ๘໘ ๙໙");

        static Dictionary<char, string> Letters(string s) { return s.Split(' ').ToDictionary(x => x[0], x => x.Substring(1)); }

        /// <summary>The first letters of a syllable in Lao, the usual way first, with what each costs.</summary>
        static IEnumerable<KeyValuePair<string, double>> Onset(string o)
        {
            if (o.Length == 0) { yield return Pair("", 0); yield break; } // a shape with its letters spelled out (บริ)
            if (o.Length == 2)
            {
                if (o == "อย") { yield return Pair("ຢ", 0); yield break; }
                if (o[0] == 'ห')
                {
                    char n = o[1];
                    yield return Pair(n == 'ม' ? "ໝ" : n == 'น' ? "ໜ" : n == 'ล' || n == 'ร' ? "ຫຼ" : n == 'ง' ? "ຫງ" : n == 'ว' ? "ຫວ" : "ຫຍ", 0);
                    yield break;
                }
                if (o == "ทร") yield return Pair("ຊ", 0.1); // ทราย → ຊາຍ
                foreach (char c in First[o[0]])
                {
                    if (o[1] == 'ว') yield return Pair(c + "ວ", 0);
                    else
                    {
                        yield return Pair(c.ToString(), 0.1);       // ปลา → ປາ: Lao drops the second letter
                        yield return Pair(c + (o[1] == 'ล' ? "ລ" : "ຣ"), 0.9);
                    }
                }
                yield break;
            }
            string all = First[o[0]];
            for (int i = 0; i < all.Length; i++) yield return Pair(all[i].ToString(), i == 0 ? 0 : o == "ย" ? 0.15 : 0.5 + 0.1 * i);
        }

        /// <summary>The tone mark: as typed, or the other ways Lao may write the same word (โต๊ะ → ໂຕະ).</summary>
        static IEnumerable<KeyValuePair<string, double>> Tones(string t)
        {
            if (t.Length == 0) { yield return Pair("", 0); yield break; }
            bool rare = t == "๊" || t == "๋";
            yield return Pair(Marks[t[0]], rare ? 0.3 : 0);
            yield return Pair("", rare ? 0.2 : 2);
            if (t != "้") yield return Pair("້", rare ? 0.4 : 2.5);
            if (t != "่") yield return Pair("່", rare ? 1 : 2.5);
        }

        static KeyValuePair<string, double> Pair(string s, double cost) { return new KeyValuePair<string, double>(s, cost); }

        /// <summary>All likely Lao spellings of a Thai word from its letters, real Lao words first.</summary>
        List<Option> Respell(string word)
        {
            string s = word.Replace("ฤๅ", "รือ").Replace("ฤ", "รึ").Replace("ฦ", "ลึ"); // not consonants, though they sit among them
            s = Regex.Replace(s, "(?<=[สนณ])[ตทด]ร์|[ก-ฮ][ิุ]?์", ""); // silent letters (จันทร์, ศาสตร์, สัปดาห์)
            s = Regex.Replace(s, "(?<=[ัิุู][กคตชท]|เ[ก-ฮ][ตช])ร(?![ะ-ู็-๋])", ""); // บัตร, สมัคร
            // สนาม → ສະໜາມ, แสดง → ສະແດງ: Lao writes the short "a", and the high sound it gives the next letter.
            var ways = new List<string> { s };
            ways.Add(Regex.Replace(s, "^([ขฉถผฝสตจ])([มนลวยง])", "$1ะห$2"));
            ways.Add(Regex.Replace(s, "^([เแโไ])([ขฉถผฝสตจชพ])([ก-ฮ])", "$2ะ$1$3"));
            ways.Add(Regex.Replace(s, "^([เแโไ])([ขฉถผฝสตจ])([มนลวยง])", "$2ะ$1ห$3"));
            return ways.Distinct().SelectMany(Read).GroupBy(o => o.Lao).Select(g => g.OrderByDescending(o => o.Quality).First())
                       .OrderByDescending(o => o.Quality).Take(8).ToList();
        }

        List<Option> Read(string s)
        {
            var at = new List<KeyValuePair<string, double>>[s.Length + 1];
            at[0] = new List<KeyValuePair<string, double>> { Pair("", 0) };
            for (int i = 0; i < s.Length; i++)
            {
                if (at[i] == null) continue;
                // Keep the best few dozen ways to read the letters so far.
                var here = at[i].GroupBy(x => x.Key).Select(g => g.OrderBy(x => x.Value).First()).OrderBy(x => x.Value).Take(40).ToList();
                at[i] = null;
                bool any = false;
                foreach (var shape in Shapes)
                {
                    var m = shape.Key.Match(s, i);
                    if (!m.Success) continue;
                    // A vowel or mark can't start the next syllable: this reading cut one in two.
                    int end = i + m.Length;
                    if (end < s.Length && "ะัาำิีึืฺุู็่้๊๋".IndexOf(s[end]) >= 0) continue;
                    string f = m.Groups["f"].Success ? (Last.ContainsKey(m.Groups["f"].Value[0]) ? Last[m.Groups["f"].Value[0]] : null) : "";
                    if (f == null) continue; // ห, อ, ผ … never end a syllable
                    any = true;
                    string v = m.Groups["v"].Success ? Marks[m.Groups["v"].Value[0]] : "";
                    string tone = m.Groups["t"].Success ? m.Groups["t"].Value : "";
                    // A lone letter read with a short "a" (สบาย) is the last thing to try.
                    double shapeCost = 0.1 + (m.Length == 1 ? 0.5 : 0) + (m.Groups["x"].Success ? 0.1 : 0);
                    for (int q = 0; q < shape.Value.Length; q++)
                        foreach (var o in Onset(m.Groups["o"].Value))
                            foreach (var t in Tones(tone))
                            {
                                string syl = shape.Value[q].Replace("{o}", o.Key).Replace("{v}", v).Replace("{t}", t.Key).Replace("{f}", f);
                                double cost = shapeCost + q * 0.1 + o.Value + t.Value - (k.IsEveryday(syl) ? 0.25 : 0);
                                foreach (var h in here) Add(at, end, h.Key + syl, h.Value + cost);
                            }
                }
                if (!any) // half a syllable, a digit, ๆ: the letter itself
                {
                    string lao = Letter(s[i]);
                    double cost = "ๆฯ๐๑๒๓๔๕๖๗๘๙".IndexOf(s[i]) >= 0 ? 0.1 : 3;
                    foreach (var h in here) Add(at, i + 1, h.Key + lao, h.Value + cost);
                }
            }
            var list = new List<Option>();
            if (at[s.Length] == null) // no reading fits: letter by letter
            {
                list.Add(new Option { Lao = string.Concat(s.Select(Letter)), Quality = 0.05 });
                return list;
            }
            foreach (var g in at[s.Length].GroupBy(x => x.Key))
                list.Add(new Option { Lao = g.Key, Quality = Math.Max(0.05, Real(g.Key) - 0.45 * g.Min(x => x.Value)) });
            return list;
        }

        static string Letter(char c)
        {
            return Marks.ContainsKey(c) ? Marks[c] : First.ContainsKey(c) ? First[c].Substring(0, 1) : c == 'ฤ' ? "ຣຶ" : c.ToString();
        }

        static void Add(List<KeyValuePair<string, double>>[] at, int i, string lao, double cost)
        {
            if (at[i] == null) at[i] = new List<KeyValuePair<string, double>>();
            at[i].Add(Pair(lao, cost));
        }

        /// <summary>How surely this is a Lao word: everyday, in the dictionary, common in text, or (0.8) just letters.</summary>
        double Real(string w)
        {
            double common = Math.Min(0.5, Math.Log10(1 + k.Frequency(w)) * 0.1);
            if (k.IsEveryday(w)) return 3 + common;
            if (Karaoke.InDictionary(w)) return 2.5 + common;
            if (k.IsRealWord(w) && !k.IsFragment(w) && k.Frequency(w) >= 50) return 1.8 + common;
            return 0.8;
        }
    }
}
