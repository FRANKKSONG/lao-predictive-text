using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PredictiveText
{
    /// <summary>
    /// "Karaoke" Lao (Lao written with English letters, the way people chat: "khob jai lai lai", "krb jai",
    /// "bor pen nyang") back into Lao script: ຂອບໃຈຫຼາຍໆ. There's no fixed spelling, so it works by sound
    /// patterns: every Lao word in the lexicon is turned into a rough Latin form, and both sides are reduced to their
    /// consonant "skeleton" (k-b-j for khob jai / krb jai / kopchai). Words are matched on that, then ranked by how
    /// close the vowels are, how common the word is and which words usually go together.
    /// </summary>
    internal sealed class Karaoke
    {
        sealed class Entry
        {
            public string Word;   // Lao script
            public string Sound;  // normalized Latin form with vowels
            public string Fine;   // the same keeping kh/k, th/t/d, ph/p/b, ny/y apart (an exact spelling wins)
            public double Weight; // how common, 0..1
            public double Staged = -1; // as common as its other-tone siblings (ພໍ / ພໍ່ / ພໍ້), for the plain → ່ → ້ order; -1 = not
            public int Tone;           // its tone stage (ToneRank)
            public bool Chat;     // one of ChatWords
            public int Pair;      // a two-part dictionary word (ລຳໂພງ): how often its parts appear together, else 0
            public string FineWhole; // the word heard as one piece, for what's typed joined ("sathanakarn"); Fine is by syllable
        }

        readonly Dictionary<string, List<Entry>> bySkeleton = new Dictionary<string, List<Entry>>();
        readonly Lexicon lex;
        const int MaxLetters = 14; // longest Latin piece one Lao word can match

        /// <summary>
        /// Words people chat with all the time. The word lists come from news and Wikipedia, where ໜອງ (pond) beats
        /// ນ້ອງ (younger sibling / sweetheart); these get counted as very common.
        /// </summary>
        static readonly HashSet<string> ChatWords = new HashSet<string>
        {
            "ນ້ອງ","ອ້າຍ","ເອື້ອຍ","ນ້ອງສາວ","ນ້ອງຊາຍ","ພີ່ນ້ອງ","ເພິ່ນ","ນະ","ເຈົ້າ","ຂ້ອຍ","ເຂົາ","ເຮົາ","ໂຕ","ບໍ່","ແມ່ນ","ຫຍັງ","ເດີ","ເນາະ","ຄິດຮອດ","ມື້","ນີ້","ສະບາຍດີ","ບໍ່ເປັນຫຍັງ","ຂອບ","ໃຈ","ສະບາຍ","ຮັກ","ກິນ","ເຂົ້າ",
            "ນອນ","ໄປ","ມາ","ຢູ່","ໃສ","ແລ້ວ","ຈັກ","ໂມງ","ຫຼາຍ","ດີ","ສະບາຍ","ຂອບໃຈ","ເປັນ","ແນວໃດ","ແນວ","ໃດ","ເຮັດ","ຄືກັນ",
            "ເບິ່ງ","ຟັງ","ໂທ","ລໍ","ຖ້າ","ຮູ້","ເຂົ້າໃຈ","ເຫັນ","ງາມ","ຮອດ","ຄິດ","ມື້ນີ້","ມື້ອື່ນ","ມື້ວານ","ຕອນນີ້","ດຽວນີ້","ແທ້",
            "ເລີຍ","ກໍ","ຈະ","ໄດ້","ນໍ","ເດີ້","ເນີ","ໂອເຄ","ຂໍໂທດ","ສົ່ງ","ເອົາ","ຢາກ","ມັກ","ຫວັງ","ລົມ",
            "ອອກ","ເຮືອນ","ວຽກ","ເລີກ","ກັບ","ນຳ","ໃຫ້","ແດ່","ຈັ່ງ","ຊັ້ນ","ດຽວ","ຈັ່ງຊັ້ນ","ຄິດຫາ","ຫິວ","ອີ່ມ","ເມື່ອຍ",
        };

        static readonly HashSet<string> KeepAsTyped = new HashSet<string>
        {
            "ok", "okay", "oke", "lol", "haha", "hahah", "hahaha", "hehe", "heheh", "hmm", "hmmm", "omg", "wtf", "ya", "yes", "no",
            "bye", "hi", "hello", "i", "my", "gym", "okie", "oukie", "okey", "mv", "hbd", "happy", "birthday", "sorry", "love", "miss", "you", "baby", "babe", "bb",
            // names you call each other
            "bii", "babii", "buii", "babi", "bby",
            // tech words stay English in Lao chat (Frank, 2026-11-26); ອິນເຕີເນັດ etc. only if typed in Lao
            "internet", "online", "facebook", "file", "email", "wifi", "app", "link",
        };

        // Karaoke spellings that happen to be English words too: they don't make a sentence English.
        /// <summary>
        /// Spellings with a Lao meaning that are also everyday English words: the sentence decides ("code sua" ໂຄດຊົ່ວ,
        /// "vibe code" stays English).
        /// </summary>
        static readonly HashSet<string> EnglishToo = new HashSet<string> { "code" };

        /// <summary>The next typed word after position <paramref name="at"/> (letters only, lower case), "" at the end.</summary>
        /// <paramref name="spaceBefore"/>: where the typed spaces were (the letters have none).
        static string NextTypedWord(string s, int at, IList<bool> spaceBefore)
        {
            if (at >= s.Length || !spaceBefore[at]) return ""; // not the end of a typed word
            int j = at + 1;
            while (j < s.Length && !spaceBefore[j] && s[j] < 128 && char.IsLetter(s[j])) j++;
            return s.Substring(at, j - at).ToLowerInvariant();
        }

        /// <summary>A typed word that reads as English: a known English word that isn't (only) a karaoke spelling.</summary>
        bool Englishish(string w)
        {
            if (w.Length < 3 || !w.All(c => c < 128 && char.IsLetter(c)) || LooksEnglishButLao.Contains(w)) return false;
            string[] k;
            return (EnglishToo.Contains(w) || !TryKnown(w, out k)) && lex.Frequency(w) >= 30;
        }

        static readonly HashSet<string> LooksEnglishButLao = new HashSet<string> { "pen", "man", "ma", "sai", "dai", "nong", "bor", "bo", "hak", "der", "dee", "lai", "pai", "jai", "yu", "ni", "na", "me", "mee", "ban", "kin", "son", "hai", "lao", "ka", "ko", "tam", "mai", "tai", "nam", "sam", "hot", "hod", "het", "king", "tong", "long", "ying", "sing", "bai", "pa", "ja", "jao", "khao", "laew", "leo", "dek", "pom", "phom", "ber", "bet", "fan", "tee", "ti", "day", "de", "load", "war", "sun", "gon", "hao" };

        static readonly HashSet<string> EnglishBefore = new HashSet<string> { "love", "miss", "see", "thank", "thanks", "for", "to", "with", "and" };

        /// <summary>
        /// Spellings with known meanings, taught by a real Lao chatter (shortcuts like "t", "kh", "c", and common words
        /// as they're actually typed: "nrn", "brk", "vk"). The first meaning is the usual one; the words around it
        /// (Phrases, word pairs) and the ones you use yourself can pick another.
        /// </summary>
        static readonly Dictionary<string, string[]> Known = BuildKnown(new[]
        {
            // people
            "kh=ຂ້ອຍ|ເຂົາ|ເຂົ້າ", "khoy=ຂ້ອຍ", "khoi=ຂ້ອຍ", "ku=ກູ", "gu=ກູ", "hao=ເຮົາ", "mg=ມຶງ", "phuak=ພວກ", "phk=ພວກ", "ph=ເພິ່ນ|ໃຜ", "phern=ເພິ່ນ", "phai=ໃຜ", "j=ຈະ|ເຈົ້າ|ເຈ້", "jao=ເຈົ້າ",
            "aiy=ອ້າຍ", "saiy=ຊາຍ", "sao=ສາວ", "euay=ເອື້ອຍ", "nrng=ນ້ອງ", "n=ນ້ອງ|ນີ້", "pn=ພີ່ນ້ອງ", "phinrng=ພີ່ນ້ອງ", "pnrng=ພີ່ນ້ອງ", "pinrng=ພີ່ນ້ອງ",
            "mu=ໝູ່|ໝູ", "fan=ແຟນ", "mae=ແມ່", "louk=ລູກ", "khn=ຄົນ", "lao=ລາວ",
            // not / question / yet
            "br=ບໍ່|ບໍ", "b=ບໍ່|ບໍ", "bah=ບໍ່", "y=ຍັງ|ຫຍັງ", "yang=ຍັງ|ຫຍັງ", "nyang=ຫຍັງ", "yg=ຍັງ|ຫຍັງ",
            // little words
            "t=ທີ່|ທີ|ຕໍ່", "th=ທີ່", "ti=ທີ່", "tee=ຕີ້|ຕິ|ຕີ", "tii=ຕີ້|ຕິ|ຕີ", "ti=ຕິ|ຕີ|ຕີ້", "u=ຢູ່", "yu=ຢູ່", "sh=ໃສ", "sai=ໃສ|ໃຊ້", "saih=ໃຊ້", "c=ຊິ", "si=ຊິ", "kl=ກຳລັງ",
            "ja=ຈະ", "phc=ເພາະ", "wa=ວ່າ|ຫວາ", "wah=ຫວະ|ວ່າ", "war=ຫວາ|ວ່າ", "sbc=ສະເບາະ", "la=ລະ", "lah=ລະ",
            "ka=ກະ|ກໍ", "ga=ກະ|ກໍ", "k=ກໍ|ກະ", "lw=ແລ້ວ", "leo=ແລ້ວ", "laew=ແລ້ວ", "tae=ແຕ່", "hai=ໃຫ້", "haih=ໃຫ້",
            "dh=ໄດ້|ໃດ", "dai=ໄດ້|ໃດ", "daih=ໄດ້", "d=ດີ|ໂດຍ", "di=ດີ", "dee=ດີ", "dd=ດີໆ", "dw=ດຽວ", "juk=ຈັກ", "noii=ໜ້ອຍ", "noi=ໜ້ອຍ",
            "niz=ນິດ", "nae=ແນ່", "num=ນຳ|ນ້ຳ", "khue=ຄື", "jg=ຈັ່ງ|ຈິງ|ຈັງ|ຈຶ່ງ", "lg=ເລື່ອງ", "lery=ເລີຍ",
            "eik=ອີກ", "thae=ແທ້", "trng=ຕ້ອງ", "nung=ໜຶ່ງ|ນຶ່ງ", "un=ອັນ", "nun=ນັ້ນ", "ni=ນີ້", "nee=ນີ້|ໜີ້",
            // endings
            "nah=ນະ|ໜາ", "na=ນະ|ໜ້າ", "ner=ເນີ", "der=ເດີ້", "ery=ເອີຍ", "lue=ຫຼື|ລື", "nue=ນຶ|ນື້|ເນາະ", "bc=ເບາະ", "ler=ຫວາ|ບໍ|ນຶ|ເລີ", "z=ແຊັດ", "therng=ເຖິງ", "ttherng=ເຖິງ", "thueng=ເຖິງ", "theung=ເຖິງ", "nc=ເນາະ", "nor=ເນາະ", "day=ເດ", "dey=ເດ", "de=ເດ", "deh=ເດ", "dayh=ເດະ", "hun=ຫັ້ນ", "harn=ຫັ້ນ|ຮ້ານ",
            "doii=ໂດຍ", "doi=ໂດຍ", "doy=ໂດຍ", "ah=ອະ", "du=ດຸ",
            // things and doing
            "h=ເຮັດ", "hy=ເຮັດຫຍັງ", "hyu=ເຮັດຫຍັງຢູ່", "het=ເຮັດ", "bg=ເບິ່ງ", "hg=ຫ້ອງ|ໂຮງ", "hn=ຮຽນ|ເຫັນ", "khg=ເຄື່ອງ|ຂອງ", "khrng=ຂອງ", "khong=ຂອງ|ຄົງ",
            "brn=ບ່ອນ", "brk=ບອກ", "barn=ບ້ານ", "nrn=ນອນ", "krn=ກ່ອນ", "trn=ຕອນ", "hrd=ຮອດ", "vk=ວຽກ", "hup=ຮັບ|ຮູບ",
            "arb=ອາບ", "lod=ລົດ|ໂລດ", "load=ໂລດ", "ao=ເອົາ", "sun=ຊັ້ນ", "lae=ແຫຼະ|ແລະ", "gon=ກ່ອນ|ກ້ອນ|ກົນ|ກົ້ນ", "kai=ໄກ", "nar=ໜ້າ|ນ່າ", "hin=ຫິນ", "khup=ຂັບ", "kup=ກັບ", "phuk=ພັກ|ຜັກ", "phrn=ຜ່ອນ", "pheng=ເພງ", "thum=ທຳ",
            "mun=ມັນ", "khuen ni=ຄືນນີ້", "khuen nee=ຄືນນີ້", "khuen nii=ຄືນນີ້", "kheun ni=ຄືນນີ້", "phalard lom=ພະລາດລົ້ມ", "phalad lom=ພະລາດລົ້ມ", "pha lard lom=ພະລາດລົ້ມ", "code=ໂຄດ", "kod=ໂຄດ", "nae num=ແນະນຳ", "naenum=ແນະນຳ", "teh=ເຕະ", "teh barn=ເຕະບານ", "khit wa=ຄິດວ່າ", "khitwa=ຄິດວ່າ", "kt=ຂໍໂທດ", "bh=ບໍ່ຮູ້", "bm=ບໍ່ແມ່ນ|ບໍ່ມີ", "terp=ເຕີບ", "india=ອິນເດຍ", "asean=ອາຊຽນ", "sai nee=ໄຊ້ໜີ້", "saih nee=ໄຊ້ໜີ້", "lar sud=ຫຼ້າສຸດ", "lasud=ຫຼ້າສຸດ", "lum luay=ລ້ຳລວຍ", "lek ti=ເລກທີ", "lek t=ເລກທີ", "soud mon=ສູດມົນ", "souk nyu=ຊຸກຍູ້", "kaluna=ກະລຸນາ", "vijai=ວິໄຈ", "patjai=ປັດໄຈ", "tesaban=ເທສະບານ", "tesakarn=ເທສະການ", "sumlup=ສຳລັບ", "samlub=ສຳລັບ", "yorn=ຍ້ອນ|ຢ້ອນ", "nyorn=ຍ້ອນ", "pheng=ເພງ", "munkud=ມຸງກຸດ", "mungkut=ມຸງກຸດ", "patjuban=ປັດຈຸບັນ|ປະຈຸບັນ", "pathjuban=ປັດຈຸບັນ|ປະຈຸບັນ", "saneh=ສະເໜ່|ສະເໜ", "sanae=ສະເໜ່|ສະເໜ", "thaiy=ຖ່າຍ|ທາຍ|ທ້າຍ", "saphor=ສະເພາະ", "sa phor=ສະເພາະ", "saphoh=ສະເພາະ", "sa phoh=ສະເພາະ", "phor=ພໍ|ເພາະ|ພໍ່", "phoh=ເພາະ", "thuk thaiy=ທັກທາຍ", "tuk thaiy=ທັກທາຍ",
            // Frank 2026-11-25 (hard sentences)
            "mah=ມ້າ|ມະ", "mar=ໝາ|ມາ", "nu=ໜູ|ນຸ", "nai=ໃນ|ນາຍ", "suer=ເສື້ອ|ເຊື່ອ", "gai=ໄກ່|ໄກ", "nuay=ໜ່ວຍ",
            "prabang=ພະບາງ", "luangprabang=ຫຼວງພະບາງ", "luang prabang=ຫຼວງພະບາງ", "beb=ແບບ", "mic=ໄມ", "kaih=ໃກ້", "thai=ໄທ", "taela=ແຕ່ລະ", "tae la=ແຕ່ລະ", "ok=ໂອເຄ|ອອກ", "baeb=ແບບ", "or air=ອໍ້ແອ້", "orair=ອໍ້ແອ້", "khee ngai=ຂີ້ໄງ່", "phay=ເພ", "pay=ເປ|ເປ້", "lolay=ໂລເລ", "so say=ໂຊເຊ", "thay=ເທ|ເທ້", "kay=ເກ້|ເກ", "aey=ເອ້|ເອ", "ae=ເອ້|ແອ", "say=ເຊ", "lay=ເລ|ເລ່", "tha lay=ທະເລ", "thalay=ທະເລ", "ka fay=ກາເຟ", "kafay=ກາເຟ", "lod may=ລົດເມ", "lung lay=ລັງເລ", "lunglay=ລັງເລ", "thum thay=ທຸ່ມເທ", "sa nay=ສະເໜ່", "sanay=ສະເໜ່", "pay phay=ເປ່ເພ", "khueang aey=ເຄື່ອງເອ້", "jay=ເຈ້", "khuet=ຄຶດ|ຄິດ", "khued=ຄຶດ|ຄິດ", "khuet hrd=ຄຶດຮອດ", "khued hrd=ຄຶດຮອດ", "kao=ເກົ່າ|ເກົ້າ|ເກົາ|ກ້າວ", "beung=ເບິ່ງ", "berng=ເບິ່ງ", "beng=ເບິ່ງ", "houp=ຮູບ", "hoop=ຮູບ", "hub=ຮັບ", "hab=ຮັບ", "hap=ຮັບ", "gao=ເກົ້າ|ເກົາ|ເກົ່າ|ກາວ|ກ່າວ", "kha=ຄ່າ|ຂາ|ຄາ", "tarng=ຕ່າງ", "ton=ຕົ້ນ|ຕົນ|ຕອນ", "maih=ໄມ້|ໄໝ້", "luern=ເລື່ອນ", "khun=ຂັ້ນ|ຄຸນ", "khor=ຂໍ|ຂໍ້", "moun=ມູນ", "moon=ມູນ", "mune=ມູນ", "luea=ເຫຼືອ", "luer=ເຫຼືອ", "leur=ເຫຼືອ", "leuar=ເຫຼືອ", "thun=ທັນ", "sou=ສູ່", "suu=ສູ່", "luerng=ເລື່ອງ", "leurng=ເລື່ອງ", "tha harn=ທະຫານ", "thaharn=ທະຫານ", "taharn=ທະຫານ", "thahan=ທະຫານ", "tahan=ທະຫານ", "mia=ເມຍ", "mear=ເມຍ", "eng=ເອງ", "ayng=ເອງ", "phua=ຜົວ", "phuar=ຜົວ", "beer=ເບຍ", "bia=ເບຍ", "bear=ເບຍ", "lao khao=ເຫຼົ້າຂາວ", "lao=ລາວ|ເຫຼົ້າ", "vun=ວັນ", "wun=ວັນ", "van=ວັນ", "jer=ເຈິ|ເຈີ", "jur=ເຈິະ", "har=ຫາ", "suki=ສຸກີ້", "teenoy=ຕີນ້ອຍ", "suki teenoy=ສຸກີ້ ຕີນ້ອຍ", "tai=ຕາຍ|ໃຕ້|ໄທ", "taiy=ຕາຍ", "game=ເກມ", "gem=ເກມ", "phu=ຜູ້", "khj=ເຂົາເຈົ້າ|ຂະເຈົ້າ", "kar=ກ້າ|ກະ", "tr=ຕໍ່", "sei=ເສີຍ", "ser=ເສີຍ", "neung=ໜຶ່ງ", "nueng=ໜຶ່ງ", "ern=ເອີ້ນ", "geng=ເກັ່ງ", "huehue=ຮື່", "hue=ຮື່", "hue hue=ຮື່", "jg c=ຈັ່ງຊີ້", "jgc=ຈັ່ງຊີ້", "jung c=ຈັ່ງຊີ້", "i sus=ໄອ້ສັດ", "ai sus=ໄອ້ສັດ", "isus=ໄອ້ສັດ", "vw=ເວົ້າ", "phg=ເພງ", "bn=ບ້ານ", "vung=ຫວ່າງ|ຫວັງ", "wung=ຫວ່າງ|ຫວັງ", "py=ປີ|ໄປ", "maii=ໃໝ່", "laos=ລາວ", "bor=ບໍ່|ບໍ", "tar=ຕາ|ທາ", "sum=ສ່ຳ|ຊ້ຳ|ຊຶມ", "kung=ກັງ", "kod=ກົດ", "kung kod=ກັງກົດ", "kery=ເຄີຍ", "gaeng=ແກງ", "kaeng=ແກງ", "keng=ເກັ່ງ|ແກງ", "luem=ລືມ", "lum=ລືມ", "su=ສຸ|ສູ່", "hed=ເຮັດ", "nw=ແນວ", "elee=ອີ່ຫຼີ", "ilee=ອີ່ຫຼີ", "patised=ປະຕິເສດ", "pasa=ພາສາ", "mong=ໂມງ", "dww=ດຽວ", "ban=ບ້ານ|ບານ", "ut=ອັດ", "ud=ອັດ", "ard=ອາດ", "art=ອາດ", "aat=ອາດ", "aad=ອາດ", "sia=ເສຍ", "sear=ເສຍ", "larn=ຫຼານ|ລານ", "pha=ພາ|ຜ້າ|ພະ", "thw=ທ່ຽວ", "tiew=ທ່ຽວ", "thiew=ທ່ຽວ", "teaw=ທ່ຽວ", "loung=ລຸງ", "lung=ລຸງ|ຫຼັງ", "ta=ຕາ|ຖ້າ", "tha=ຖ້າ|ທາ", "kor=ກໍ", "gor=ກໍ", "juk ka jy=ຈັກກະຈີ້", "juk ka jee=ຈັກກະຈີ້", "jukkajy=ຈັກກະຈີ້", "ka diem=ກະດຽມ", "ka diam=ກະດຽມ", "ga diem=ກະດຽມ", "ga diam=ກະດຽມ", "kadiem=ກະດຽມ", "kadiam=ກະດຽມ", "mh=ໂມງ|ມື້", "mii=ມີ", "nii=ນີ້", "daii=ໄດ້", "dhh=ໄດ້", "ty=ຕີ້", "teen=ຕີນ", "un ta lai=ອັນຕະລາຍ", "untalai=ອັນຕະລາຍ", "an ta lai=ອັນຕະລາຍ", "antalai=ອັນຕະລາຍ", "jong=ຈົ່ງ|ຈອງ", "waih=ໄວ້", "wai=ໄວ|ໄວ້", "chat=ແຊັດ", "khee=ຂີ້|ຂີ່", "khi=ຂີ້|ຂີ່", "khitua=ຂີ້ຕົວະ", "kheetua=ຂີ້ຕົ້ວ", "khee tua=ຂີ້ຕົວະ", "khi tua=ຂີ້ຕົ້ວ", "dao=ດາວ|ດຽວ|ໃດ", "kajai=ກະຈາຍ", "ka jai=ກະຈາຍ", "kra jai=ກະຈາຍ", "soy=ຊ່ວຍ|ຊ່ອຍ", "pert=ເປີດ", "perd=ເປີດ", "pud=ປິດ", "hong=ຫ້ອງ|ໂຮງ", "piw=ປິວ|ຜິວ", "arf=ອາບ", "arff=ອາບ", "thuea=ເທື່ອ", "tuea=ເທື່ອ", "buea=ເບື່ອ", "beua=ເບື່ອ", "duean=ເດືອນ", "deuan=ເດືອນ", "duan=ເດືອນ", "jmz=ຈັ່ງແມ່ນຊາດ", "jms=ຈັ່ງແມ່ນຊາດ", "heup=ຮຶບ|ຮືບ|ຫຶບ|ຫືບ", "huep=ຮຶບ|ຮືບ|ຫຶບ|ຫືບ", "sati=ສະຕິ", "loud=ຫຼຸດ", "lud=ຫຼຸດ", "lood=ຫຼຸດ", "see=ສີ", "daeng=ແດງ", "deng=ແດງ", "som=ສົ້ມ|ສົມ", "leuang=ເລື່ອງ|ເຫຼືອງ", "lueang=ເລື່ອງ|ເຫຼືອງ", "luang=ເຫຼືອງ|ຫຼວງ", "khiew=ຂຽວ", "khieo=ຂຽວ", "kheow=ຂຽວ", "khiaw=ຂຽວ", "fa=ຟ້າ", "far=ຟ້າ", "muang=ມ່ວງ|ເມືອງ", "bua=ບົວ", "orn=ອ່ອນ|ອອນ", "onn=ອ່ອນ|ອອນ", "tarn=ຕານ", "thao=ເທົາ|ເທົ່າ", "tao=ເທົາ|ເຕົາ", "dum=ດຳ", "dam=ດຳ", "kham=ຄຳ", "thong=ທອງ", "chomphu=ຊົມພູ", "somphu=ຊົມພູ", "it=ອິດ", "saed=ແສດ", "mon=ໝົ່ນ|ມົນ", "kularb=ກຸຫຼາບ", "kulab=ກຸຫຼາບ", "khem=ເຂັ້ມ", "kem=ເຂັ້ມ", "kae=ແກ່", "jang=ຈາງ", "sod=ສົດ", "sot=ສົດ", "om=ອົມ", "suea=ເສື້ອ", "seua=ເສື້ອ", "krim=ຄີມ", "kheem=ຄີມ", "bej=ເບຈ", "beige=ເບຈ", "kaki=ກາກີ", "khaki=ກາກີ", "suay=ສວຍ|ຊ່ວຍ|ຊ່ອຍ", "muan=ມ່ວນ", "huay=ຫວຍ|ຫ້ວຍ", "duay=ດ້ວຍ", "kuay=ກ້ວຍ", "hua=ຫົວ|ເຮືອ", "mai=ໃໝ່|ໄມ້|ໄໝ", "muk=ມັກ", "mak=ມັກ", "pen=ເປັນ", "kun=ກັນ", "nit=ນິດ", "tharm=ຖາມ", "naruk=ໜ້າຮັກ|ນ່າຮັກ", "nahuk=ໜ້າຮັກ|ນ່າຮັກ", "yar=ຢາ|ຢ່າ", "lup=ຫຼັບ", "luerng=ເລື່ອງ", "man=ແມ່ນ", "mn=ແມ່ນ", "mue=ມື້", "kin=ກິນ", "khao=ເຂົ້າ|ເຂົາ|ຂາວ|ຂ່າວ", "huk=ຮັກ", "hak=ຮັກ",
            "yark=ຢາກ", "ork=ອອກ", "lin=ຫຼິ້ນ", "khit=ຄິດ", "sue=ຊື້|ຊື່", "mueay=ເມື່ອຍ", "lom=ລົມ", "toh=ໂຕ|ໂທ", "thom=ທ້ອມ|ຖ່ອມ|ຖົມ", "din=ດິນ",
            "yarng=ຢ່າງ", "khuen=ຂຶ້ນ", "hen=ເຫັນ", "ngern=ເງິນ", "laiy=ຫຼາຍ", "lai=ຫຼາຍ", "rlaii=ຫຼາຍ", "pai=ໄປ", "ma=ມາ",
            "mi=ມີ|ມິ", "mee=ມີ", "me=ມີ", "wao=ເວົ້າ", "fung=ຟັງ", "hu=ຮູ້", "r=ຮູ້", "w=ເວົ້າ", "kn=ຂອບໃຈ", "p=ໄປ", "m=ມາ|ມີ", "l=ແລ້ວ|ຫຼາຍ",
            // From the Gemini review (merged with what Frank taught; his order first).
            "khao jai=ເຂົ້າໃຈ", "khaojai=ເຂົ້າໃຈ", "kj=ເຂົ້າໃຈ|ຂອບໃຈ", "khob jai=ຂອບໃຈ", "khobjai=ຂອບໃຈ", "kop jai=ຂອບໃຈ", "kopjai=ຂອບໃຈ", "kbj=ຂອບໃຈ", "sa bai dee=ສະບາຍດີ", "sabaidee=ສະບາຍດີ", "sa bai di=ສະບາຍດີ", "sabaidi=ສະບາຍດີ", "sbd=ສະບາຍດີ", "sa bai=ສະບາຍ", "sabai=ສະບາຍ", "br pen y=ບໍ່ເປັນຫຍັງ", "bor pen yang=ບໍ່ເປັນຫຍັງ", "bpy=ບໍ່ເປັນຫຍັງ", "khit hrd=ຄິດຮອດ", "khithrd=ຄິດຮອດ", "khit hod=ຄິດຮອດ", "khithod=ຄິດຮອດ", "kid hod=ຄິດຮອດ", "kid hrd=ຄິດຮອດ", "khit har=ຄິດຫາ", "khithar=ຄິດຫາ", "khor thod=ຂໍໂທດ", "khorthod=ຂໍໂທດ", "khor tod=ຂໍໂທດ", "kho thot=ຂໍໂທດ", "khue kun=ຄືກັນ", "khuekun=ຄືກັນ", "khu kun=ຄືກັນ", "khue kan=ຄືກັນ", "khn sun=ຄັນຊັ້ນ", "khan sun=ຄັນຊັ້ນ", "khun sun=ຄັນຊັ້ນ", "jg sun=ຈັ່ງຊັ້ນ", "jung sun=ຈັ່ງຊັ້ນ", "jang san=ຈັ່ງຊັ້ນ", "jg dh=ຈັ່ງໃດ", "jung dai=ຈັ່ງໃດ", "jang dai=ຈັ່ງໃດ", "nw dh=ແນວໃດ", "naew dai=ແນວໃດ", "neo dai=ແນວໃດ", "thao dh=ເທົ່າໃດ", "thao dai=ເທົ່າໃດ", "tao dai=ເທົ່າໃດ", "parn dh=ປານໃດ", "pan dai=ປານໃດ", "sum dh=ສ່ຳໃດ", "sam dai=ສ່ຳໃດ", "juk noi=ຈັກໜ້ອຍ", "juk noii=ຈັກໜ້ອຍ", "juk mong=ຈັກໂມງ", "juk mh=ຈັກໂມງ", "br hu=ບໍ່ຮູ້", "bor hu=ບໍ່ຮູ້", "br man=ບໍ່ແມ່ນ", "bor man=ບໍ່ແມ່ນ", "br dh=ບໍ່ໄດ້", "bor dai=ບໍ່ໄດ້", "br mi=ບໍ່ມີ", "bor mee=ບໍ່ມີ", "man lw=ແມ່ນແລ້ວ", "man leo=ແມ່ນແລ້ວ", "h vk=ເຮັດວຽກ", "het viak=ເຮັດວຽກ", "hed viak=ເຮັດວຽກ", "lerk vk=ເລີກວຽກ", "leuk viak=ເລີກວຽກ", "mue ni=ມື້ນີ້", "mueni=ມື້ນີ້", "mue nee=ມື້ນີ້", "mue uen=ມື້ອື່ນ", "mue euen=ມື້ອື່ນ", "mue eun=ມື້ອື່ນ", "mue van=ມື້ວານ", "mue wan=ມື້ວານ", "mue warn=ມື້ວານ", "mue hue=ມື້ຮື", "mue suen=ມື້ຊືນ", "trn ni=ຕອນນີ້", "trn nee=ຕອນນີ້", "ton ni=ຕອນນີ້", "ton nee=ຕອນນີ້", "diao ni=ດຽວນີ້", "diew ni=ດຽວນີ້", "dw ni=ດຽວນີ້", "dw nee=ດຽວນີ້", "suang ni=ຊ່ວງນີ້", "suang=ຊ່ວງ", "uen=ອື່ນ", "euen=ອື່ນ", "eun=ອື່ນ|ອຸ່ນ", "warn=ວານ|ຫວານ", "sao=ສາວ|ເຊົ້າ|ຊາວ", "trn sao=ຕອນເຊົ້າ", "ton sao=ຕອນເຊົ້າ", "trn suay=ຕອນສວຍ", "thiang=ທ່ຽງ", "theang=ທ່ຽງ", "trn thiang=ຕອນທ່ຽງ", "trn bai=ຕອນບ່າຍ", "laeng=ແລງ|ແຮງ", "leng=ແລງ", "trn laeng=ຕອນແລງ", "kham=ຄຳ|ຄ່ຳ", "huean=ເຮືອນ", "heuan=ເຮືອນ", "huan=ເຮືອນ|ຫວນ", "khuen=ຂຶ້ນ|ຄືນ", "keun=ຂຶ້ນ|ຄືນ", "mue khuen=ມື້ຄືນ", "deuk=ເດິກ|ດຶກ", "derk=ເດິກ", "atith=ອາທິດ", "athit=ອາທິດ", "artit=ອາທິດ", "nathi=ນາທີ", "na thi=ນາທີ", "sua mong=ຊົ່ວໂມງ", "suamong=ຊົ່ວໂມງ", "sm=ຊົ່ວໂມງ", "vela=ເວລາ", "wela=ເວລາ", "vl=ເວລາ", "don=ດົນ|ໂດນ", "dorn=ດົນ|ດອນ", "vun jun=ວັນຈັນ", "vun ang kharn=ວັນອັງຄານ", "vun phud=ວັນພຸດ", "vun pha hud=ວັນພະຫັດ", "vun suk=ວັນສຸກ", "vun sao=ວັນເສົາ", "vun athit=ວັນອາທິດ", "phr=ພໍ່|ພໍ|ຜ່ອນ", "pa=ປາ|ປ້າ|ປະ|ພາ", "par=ພາ|ປາ|ປ້າ", "ao=ເອົາ|ອາວ", "ar=ອາ", "phor tou=ພໍ່ຕູ້", "mae tou=ແມ່ຕູ້", "tou=ຕູ້|ກູ້", "buk=ບັກ", "bak=ບັກ", "ee=ອີ່", "ii=ອີ່", "lar=ຫຼ້າ|ລ້າ", "laa=ຫຼ້າ|ລ້າ", "siao=ສ່ຽວ", "siew=ສ່ຽວ|ສິວ", "seaw=ສ່ຽວ", "moo=ໝູ່|ໝູ", "mou=ໝູ່|ໝູ", "phu bao=ຜູ້ບ່າວ", "phubao=ຜູ້ບ່າວ", "bao=ບ່າວ|ເບົາ", "phu sao=ຜູ້ສາວ", "phusao=ຜູ້ສາວ", "nong=ນ້ອງ", "nng=ນ້ອງ", "ai=ອ້າຍ|ອາຍ|ໄອ", "je=ເຈ້|ເຈິະ", "jeh=ເຈ້", "tua=ຕົວ|ໂຕ|ຕົວະ|ຕົ້ວ", "sai=ໃສ|ໃຊ້|ໃສ່|ຊ້າຍ|ຊາຍ", "saih=ໃຊ້|ໃສ່", "faw=ຟ້າວ", "fao=ຟ້າວ", "lor=ລໍ|ຫຼໍ່|ລໍ້", "lr=ລໍ|ຫຼໍ່|ແລ້ວ", "lor tha=ລໍຖ້າ", "lortha=ລໍຖ້າ", "jue=ຈື່|ຈືດ", "jeu=ຈື່|ຈືດ", "yan=ຢ້ານ", "yarn=ຢ້ານ", "nyan=ຢ້ານ|ຍານ", "khiad=ຄຽດ", "khiat=ຄຽດ", "khead=ຄຽດ", "ngorn=ງອນ", "ngon=ງອນ", "ngor=ງໍ້|ໂງ່", "tuen=ຕື່ນ", "teun=ຕື່ນ", "luk=ລຸກ|ລູກ|ລັກ", "trb=ຕອບ", "torb=ຕອບ", "tob=ຕອບ|ຕົບ", "song=ສົ່ງ|ສອງ|ຊ່ອງ|ຊອງ|ໂສ້ງ", "fak=ຝາກ", "fark=ຝາກ", "ohn=ໂອນ", "jai=ໃຈ|ຈ່າຍ", "jaiy=ຈ່າຍ|ໃຈ", "khai=ໄຂ່|ຂາຍ|ໄຂ້|ໄຂ", "khaiy=ຂາຍ", "arn=ອ່ານ|ອານ", "aan=ອ່ານ", "khian=ຂຽນ", "khien=ຂຽນ", "kian=ຂຽນ", "hian=ຮຽນ", "hean=ຮຽນ", "rian=ຮຽນ", "srn=ສອນ|ສົນ", "sorn=ສອນ|ຊ້ອນ", "son jai=ສົນໃຈ", "sonjai=ສົນໃຈ", "nung=ໜຶ່ງ|ນຶ່ງ|ນັ່ງ|ນຸ່ງ", "nang=ນັ່ງ|ນາງ|ໜັງ", "nyang=ຫຍັງ|ຍ່າງ|ຍັງ", "laen=ແລ່ນ", "len=ຫຼິ້ນ|ແລ່ນ", "yuen=ຢືນ|ຍື່ນ|ຢືມ", "nyuen=ຢືນ|ຍື່ນ", "yuem=ຢືມ", "yeum=ຢືມ", "pid=ປິດ", "pit=ປິດ|ຜິດ", "phid=ຜິດ", "phit=ຜິດ", "thuek=ຖືກ", "theuk=ຖືກ", "thuk=ທຸກ|ຖືກ", "lerk=ເລີກ", "leuk=ເລີກ|ເລືອກ|ເລິກ", "lueak=ເລືອກ", "leuak=ເລືອກ", "taeng=ແຕ່ງ|ແຕງ", "teng=ແຕ່ງ|ເຕັ່ງ", "sak=ຊັກ|ສັກ", "suk=ສຸກ|ຊັກ|ສັກ", "larng=ລ້າງ|ຫຼັງ", "lang=ລ້າງ|ຫຼັງ|ລາງ", "kua=ຄົວ|ຂົ້ວ|ກວ່າ", "khua=ຂົ້ວ|ຄົວ|ຂົວ", "tum=ຕຳ|ຕ່ຳ|ທຳ", "juen=ຈືນ", "jeun=ຈືນ", "thord=ທອດ|ຖອດ", "thod=ໂທດ|ທອດ|ຖອດ", "tod=ຕົດ|ທອດ|ໂທດ", "suea=ເສື້ອ|ເຊື່ອ|ເສືອ|ເສື່ອ", "seua=ເສື້ອ|ເຊື່ອ|ເສືອ|ເສື່ອ", "su=ສຸ|ສູ່|ສູ້|ສູ", "sou=ສູ່|ສູ້|ສູ", "suu=ສູ່|ສູ້|ສູ", "lup=ຫຼັບ|ລຶບ|ລັບ", "leup=ລຶບ", "lub=ຫຼັບ|ລຶບ|ລັບ", "keb=ເກັບ", "kep=ເກັບ", "mian=ມ້ຽນ", "haeng=ແຮງ|ແຫ້ງ|ແຫ່ງ|ແຮ້ງ", "heng=ເຮັງ|ແຮງ|ແຫ້ງ", "lrng=ລອງ|ລົງ", "tk=ຕົກ|ຖືກ", "tok=ຕົກ", "fang=ຟັງ|ຝັ່ງ|ຝັງ", "yok=ຍົກ", "nyok=ຍົກ", "seng=ເສັງ|ເຊັງ", "tuerk=ຖືກ", "liaw=ລ້ຽວ|ຫຼຽວ", "leaw=ລ້ຽວ|ແລ້ວ", "jod=ຈອດ|ຈົດ", "jord=ຈອດ", "haan=ຫ້າມ|ຮ້ານ|ຫານ", "harm=ຫ້າມ|ຫາມ", "saeb=ແຊບ", "saep=ແຊບ", "sep=ແຊບ|ເສບ", "zap=ແຊບ", "zab=ແຊບ", "nua=ນົວ", "hiw=ຫິວ", "hiew=ຫິວ", "im=ອີ່ມ", "eem=ອີ່ມ", "iim=ອີ່ມ", "ngao=ເຫງົາ|ເງົາ", "ngao nrn=ເຫງົານອນ", "nguang=ງ່ວງ", "khuk=ຄັກ", "khak=ຄັກ", "kak=ຄັກ|ກັກ", "phod=ໂພດ", "phot=ໂພດ", "ngam=ງາມ", "ngarm=ງາມ", "joy=ຈ່ອຍ|ຈ້ອຍ", "joiy=ຈ່ອຍ", "tui=ຕຸ້ຍ", "tuiy=ຕຸ້ຍ", "touy=ຕຸ້ຍ", "soung=ສູງ|ໂສ້ງ", "soong=ສູງ|ໂສ້ງ", "sung=ສູງ|ຊັງ|ສັ່ງ", "nyai=ໃຫຍ່|ຍ້າຍ", "yai=ໃຫຍ່|ຍ້າຍ|ຢາຍ", "nhai=ໃຫຍ່", "noi=ໜ້ອຍ|ນ້ອຍ", "noii=ໜ້ອຍ|ນ້ອຍ", "noy=ນ້ອຍ|ໜ້ອຍ", "nyao=ຍາວ", "yao=ຍາວ", "san=ສັ້ນ|ຊັ້ນ|ສັ່ນ", "kuang=ກວ້າງ|ກວາງ", "kwang=ກວ້າງ|ກວາງ", "khaeb=ແຄບ", "khaep=ແຄບ", "nuk=ໜັກ|ນັກ", "nak=ໜັກ|ນັກ", "hrn=ຮ້ອນ|ຮອນ", "horn=ຮ້ອນ", "hon=ຮ້ອນ|ຫອນ", "hod=ຮອດ", "nao=ໜາວ|ເນົ່າ", "nhao=ໜາວ", "oun=ອຸ່ນ", "sa=ຊະ|ສາ|ຊ້າ|ຊາ", "sar=ຊ້າ|ຊາ|ສາ", "za=ຊ້າ|ຊາ", "ngai=ໄງ່|ງ່າຍ|ຫງາຍ", "ngaiy=ງ່າຍ", "nyark=ຍາກ|ຢາກ", "nyak=ຍາກ|ຢາກ", "yak=ຢາກ|ຍາກ|ຍັກ", "phaeng=ແພງ", "paeng=ແພງ|ແປ້ງ|ແປງ", "jeb=ເຈັບ", "jep=ເຈັບ", "puay=ປ່ວຍ", "mao=ເມົາ|ເໝົາ", "khon=ຄົນ|ຂົນ", "khit=ຄິດ|ຄຶດ", "khuet=ຄຶດ", "keut=ຄຶດ|ເກີດ", "kerd=ເກີດ", "kert=ເກີດ", "khem=ເຂັ້ມ|ເຄັມ", "jang=ຈາງ|ຈ້າງ", "phed=ເຜັດ", "som=ສົ້ມ|ສົມ|ສ້ອມ", "khom=ຂົມ|ຄົມ", "khao niao=ເຂົ້າໜຽວ", "khaoniao=ເຂົ້າໜຽວ", "khao niew=ເຂົ້າໜຽວ", "khao piak=ເຂົ້າປຽກ", "khaopiak=ເຂົ້າປຽກ", "khao pun=ເຂົ້າປຸ້ນ", "khaopun=ເຂົ້າປຸ້ນ", "khao poun=ເຂົ້າປຸ້ນ", "khao jee=ເຂົ້າຈີ່", "khaojee=ເຂົ້າຈີ່", "fer=ເຝີ", "pher=ເຝີ|ເຜີ", "tam mak houng=ຕຳໝາກຮຸ່ງ", "tammakhoung=ຕຳໝາກຮຸ່ງ", "tum mak hung=ຕຳໝາກຮຸ່ງ", "mak houng=ໝາກຮຸ່ງ", "larb=ລາບ", "laab=ລາບ", "sin dard=ຊີ້ນດາດ", "sindard=ຊີ້ນດາດ", "sin dat=ຊີ້ນດາດ", "dard=ດາດ", "kai=ໄກ|ໄກ່|ໃກ້|ໄຂ່", "ka fe=ກາເຟ", "kafe=ກາເຟ", "num pun=ນ້ຳປັ່ນ", "nampan=ນ້ຳປັ່ນ", "kip=ກີບ", "kib=ກີບ", "baht=ບາດ", "bard=ບາດ", "phan=ພັນ|ປັນ", "phun=ພັນ|ພຸ້ນ", "pun=ປັນ|ປັ່ນ|ພັນ|ປຸ້ນ", "muen=ໝື່ນ|ມື່ນ", "meun=ໝື່ນ|ເໝືອນ|ມື່ນ", "muean=ເໝືອນ", "saen=ແສນ", "ta lad=ຕະຫຼາດ", "talad=ຕະຫຼາດ", "talard=ຕະຫຼາດ", "vad=ວັດ|ຫວັດ", "wad=ວັດ|ຫວັດ", "wat=ວັດ|ຫວັດ", "fai=ໄຟ|ໄຝ", "fon=ຝົນ|ຟ້ອນ", "daed=ແດດ", "mor=ໝໍ|ມໍ|ໝໍ້", "mr=ໝໍ|ມໍ", "ya=ຢາ|ຢ່າ", "khuad=ຂວດ", "keo=ແກ້ວ|ກ່ຽວ", "kaew=ແກ້ວ|ກ່ຽວ", "jork=ຈອກ", "thuay=ຖ້ວຍ", "thung=ຖົງ|ທັງ|ທົ່ງ", "thong=ທອງ|ທ້ອງ|ຖົງ", "kerp=ເກີບ", "kerb=ເກີບ", "dae=ແດ່|ເດ", "dork=ດອກ", "dok=ດອກ", "thc=ເທາະ", "lc=ເລາະ", "lorh=ເລາະ", "laoh=ເລາະ", "sue2=ຊື່ໆ", "seu2=ຊື່ໆ", "lar2=ລ້າໆ", "phii=ພີ້|ຜີ", "phi=ພີ້|ຜີ|ພີ່", "bo=ບໍ່|ບໍ", "ko=ກໍ|ກະ", "nam=ນ້ຳ|ນຳ|ນາມ", "sam=ສ່ຳ|ຊ້ຳ|ສາມ", "ying=ຍິງ|ຍິ່ງ", "pom=ຜົມ", "phom=ຜົມ|ພ້ອມ", "phorm=ພ້ອມ", "dek=ເດັກ", "dek noi=ເດັກນ້ອຍ", "deknoi=ເດັກນ້ອຍ", "ber=ເບີ|ເບື່ອ", "baet=ແບັດ", "huea=ເຮືອ|ເຫື່ອ", "heua=ເຮືອ|ເຫື່ອ", "kwa=ກວ່າ|ຂວາ", "khuam=ຄວາມ", "khwam=ຄວາມ", "kwam=ຄວາມ", "pud=ປັດ|ຜັດ|ພັດ", "dao=ດາວ|ເດົາ", "hua=ຫົວ|ຮົ້ວ|ຮົ່ວ", "harn=ຮ້ານ|ຫານ|ຫັ້ນ", "suay=ຊ່ວຍ|ຊ່ອຍ|ສວຍ", "khun=ຂັ້ນ|ຄັນ|ຂຶ້ນ|ຄຸນ", "lao=ລາວ|ເຫຼົ້າ|ເລົ່າ", "ti=ຕິ|ຕີ|ຕີ້|ທີ່", "luerng=ເລື່ອງ|ເຫຼືອງ", "leurng=ເລື່ອງ|ເຫຼືອງ", "naruk=ໜ້າຮັກ|ນ່າຮັກ", "nahuk=ໜ້າຮັກ|ນ່າຮັກ", "kn=ກ່ອນ|ກັນ|ຄົນ|ຂອບໃຈ", "kc=ເກາະ",
        });

        /// <summary>
        /// The proper spelling of a Lao word typed in pieces: ເເ (two ເ) is ແ, ໍ + າ is ຳ (ນໍາ → ນຳ, ນໍ້າ → ນ້ຳ, ສໍ່າ → ສ່ຳ).
        /// </summary>
        public static string Proper(string w)
        {
            if (w == null) return null;
            w = w.Replace("ເເ", "ແ").Replace("ໍ່າ", "່ຳ").Replace("ໍ້າ", "້ຳ").Replace("ໍາ", "ຳ").Replace("ຫນ", "ໜ").Replace("ຫມ", "ໝ").Replace("ຫລ", "ຫຼ");
            return System.Text.RegularExpressions.Regex.Replace(w, "([ະາິີຶືຸູັົໍ່້໊໋])\\1+", "$1");
        }

        static Dictionary<string, string[]> BuildKnown(string[] rows)
        {
            var d = new Dictionary<string, string[]>();
            foreach (string r in rows)
            {
                int eq = r.IndexOf('=');
                string key = r.Substring(0, eq);
                var meanings = r.Substring(eq + 1).Split('|').Select(Proper);
                string[] before;
                // Listed twice: the later row's order, then the earlier row's other meanings (none get lost).
                if (d.TryGetValue(key, out before)) meanings = meanings.Concat(before);
                d[key] = meanings.Distinct().ToArray();
            }
            return d;
        }

        /// <summary>
        /// Words that go together (ໂຮງຮຽນ, ພັກຜ່ອນ, ໄປນຳໃຜ…): when the reading puts them side by side it's very likely
        /// right. This is what lets "hg hn" be ໂຮງຮຽນ but "hg" alone ຫ້ອງ, or "man ph" ແມ່ນໃຜ but "kh huk ph" ເພິ່ນ.
        /// </summary>
        static readonly HashSet<string> Phrases = BuildPhrases(new[]
        {
            "ພັກ ຜ່ອນ", "ສວຍ ງາມ", "ງາມ ຫຼາຍ", "ວ່າ ດ້ວຍ", "ດ້ວຍ ຄວາມ", "ໜ້າ ຮັກ", "ໜ້າ ຈະ", "ຕື່ນ ສວຍ", "ຕອນ ສວຍ", "ຮ້ານ ກາເຟ", "ແຕ່ ກະ", "ຄື ເກົ່າ", "ຄື ເກົາ", "ເຂົ້າ ໄປ", "ເຂົ້າ ມາ", "ເບິ່ງ ຂ່າວ", "ອ່ານ ຂ່າວ", "ຟັງ ຂ່າວ", "ຂ່າວ ດີ", "ຄ່າ ນ້ຳ", "ຄ່າ ເຊົ່າ", "ຄ່າ ໄຟ", "ເທົ່າ ໃດ", "ຕ່າງ ກັນ", "ຕົ້ນ ໄມ້", "ຕົ້ນ ໃໝ່", "ຕອນ ຕົ້ນ", "ເລື່ອນ ຂັ້ນ", "ຂໍ້ ມູນ", "ຫົວ ຂໍ້", "ຂໍ ໂທດ", "ຄົງ ຈະ", "ຄົງ ຊິ", "ຫຼື ວ່າ", "ຊ່ວຍ ເຫຼືອ", "ເຫຼືອ ຢູ່", "ທັນ ຢູ່", "ທັນ ເວລາ", "ໄປ ສູ່", "ເລື່ອງ ນີ້", "ເລົ່າ ເລື່ອງ", "ຮູບ ນີ້", "ຖ່າຍ ຮູບ", "ໂດຍ ການ", "ຄ່ອງ ໂຕ", "ເຕະ ບານ", "ແນະນຳ ກັນ", "ຄືນ ນີ້", "ເຈົ້າ ຫວ່າງ", "ຫວ່າງ ບໍ່", "ບໍ່ ຫວ່າງ", "ຄືນນີ້ ຫວ່າງ", "ມື້ນີ້ ຫວ່າງ", "ມັນ ເໝືອນ", "ເໝືອນ ກັບ", "ພະລາດ ລົ້ມ", "ໂຄດ ຊົ່ວ", "ໂຄດ ດີ", "ໂຄດ ແຊບ", "ໂຄດ ງາມ", "ໂຄດ ເກັ່ງ", "ໂຄດ ມ່ວນ", "ໂຄດ ຮ້າຍ", "ໂຄດ ໂງ່", "ໂຄດ ຫຼໍ່", "ໂຄດ ສວຍ", "ໂຄດ ໜ້າຮັກ", "ໂຄດ ຂີ້ຄ້ານ", "ຊ່ວຍ ແນະນຳ", "ແນະ ນຳ", "ແລ້ວ ຍັງ", "ເຂົ້າ ຍັງ", "ຫຼື ຍັງ", "ແຫ່ງ ໃດ", "ຢູ່ ແຫ່ງ", "ເປີດ ອີກ", "ສາຂາ ໃດ", "ຫ້ອງ ໃດ", "ທາງ ໃດ", "ເມືອງ ໃດ", "ແຂວງ ໃດ", "ປະເທດ ໃດ", "ຄ່ອງ ຕົວ", "ບໍ່ ຄ່ອງ", "ສະພາບ ການເງິນ", "ສະພາບ ອາກາດ", "ໄຊ້ ໜີ້", "ຊົດ ໄຊ້", "ຜ້າ ຫົ່ມ", "ຫົ່ມ ຜ້າ", "ຄັນ ຮົ່ມ", "ເຂື່ອນ ໄຟຟ້າ", "ເຄື່ອນ ໄຫວ", "ຂີ້ ເຫຍື້ອ", "ຂ່າວ ຫຼ້າສຸດ", "ເລກ ທີ", "ວັນ ທີ", "ໄຕ້ ໄຟ", "ຮ້ອງ ໄຫ້", "ສູດ ມົນ", "ຢ້ອນ ຫຼັງ", "ຢ້ອນ ຄືນ", "ຍ້ອນ ວ່າ", "ຫຼາຍ ເຕີບ", "ງາມ ເຕີບ", "ຊ່ວຍ ເຕັມທີ່", "ເຮັດ ເຕັມທີ່", "ຄິດ ວ່າ", "ຂໍ ໂທດ", "ສະບາຍ ດີ", "ເຈ້ ມິ", "ມຶງ ມິ", "ເພາະ ວ່າ", "ໂດຍ ສະເພາະ", "ໂດຍ ກົງ", "ໂດຍ ລວມ", "ໂດຍ ທົ່ວໄປ", "ຮັບ ເງິນ", "ເກົ່າ ແລ້ວ", "ເມຍ ອ້າຍ", "ອ້າຍ ເອງ", "ເມຍ ຂ້ອຍ", "ຜົວ ຂ້ອຍ", "ຂ້ອຍ ເອງ", "ເຂົາ ເອງ", "ເຈົ້າ ເອງ", "ກິນ ເບຍ", "ກິນ ເຫຼົ້າ", "ເບຍ ລາວ", "ເບຍ ບໍ່", "ວັນ ທີ", "ເຈິະ ກັນ", "ໄປ ເຈິະ", "ທີ່ ຮ້ານ", "ຢູ່ ທີ່", "ເລີຍ ກະ", "ມາ ຫາ", "ຫາ ຂ້ອຍ", "ຫາ ເຈົ້າ", "ເຫັນ ໜ້າ", "ຢາກ ເຫັນ", "ຢູ່ ຕີ້", "ຕີ້ ມື້", "ເຈົ້າ ກະ", "ຂ້ອຍ ກະ", "ເຂົາ ກະ", "ເພິ່ນ ກະ", "ລາວ ກະ", "ໃຜ ກະ", "ແລ້ວ ກະ", "ກະ ຍັງ", "ກະ ບໍ່", "ກະ ໄດ້", "ກະ ເປັນ", "ກະ ຄື", "ຢູ່ ຕິ", "ມາ ຕິ", "ຕິ ມື້", "ຊິ ຕາຍ", "ຈະ ຕາຍ", "ຕາຍ ແລ້ວ", "ຄິດ ຮອດ ເຈົ້າ", "ຜູ້ ໃດ", "ກ້າ ກິນ", "ກິນ ຕໍ່", "ຕໍ່ ເສີຍ", "ເຂົາເຈົ້າ ເອີ້ນ", "ຂະເຈົ້າ ເອີ້ນ", "ກັບ ເພງ", "ອອກ ຈາກ ບ້ານ", "ປີ ໃໝ່", "ຢູ່ ລາວ", "ຕາ ລະ", "ເກັ່ງ ຢູ່", "ຫຼາຍ ສໍ່າ ໃດ", "ຍັງ ບໍ່ ໄດ້ ກິນ ເຂົ້າ ຊ້ຳ", "ກັງ ກົດ", "ສີ ບົວ", "ເຄີຍ ເຫັນ ບໍ່", "ປະຕິເສດ ບໍ່ ໄດ້ ອີ່ຫຼີ ວ່າ ເກັ່ງ", "ແກງ ນ້ຳ", "ຢ່າ ລືມ ຊື້ ແກງ ນຳ ເດີ້", "ຢ່າ ສຸ ໄປ ເຮັດ ແນວ ນັ້ນ", "ພາສາ ລາວ", "ນິດ ດຽວ", "ເຂົ້າ ບ້ານ", "ໄປ ເສຍ", "ເສຍ ອີກ", "ພາ ຫຼານ", "ຫຼານ ທ່ຽວ", "ໄປ ທ່ຽວ", "ພາ ໄປ", "ພາ ເຂົ້າ", "ຕາ ລຸງ", "ຄິດ ຮອດ ຫຼານ", "ຮ້ານ ເປີດ", "ຮ້ານ ປິດ", "ໄປ ຮ້ານ", "ຮ້ານ ອາຫານ", "ບອກ ຮ້ານ", "ໂມງ ແລ້ວ", "ໂມງ ນີ້", "ໄປ ຕີ້", "ອັນຕະລາຍ ເບາະ", "ເບາະ ຫັ້ນ", "ແຮງ ໄວ້", "ຈົ່ງ ແຮງ", "ເກັບ ແຮງ", "ເວົ້າ ເຖິງ", "ເຖິງ ແຊັດ", "ແຊັດ ກັບ", "ໄປ ນຶ", "ຂີ້ ຕົ້ວ", "ຂີ່ ລົດ", "ຂີ້ ຄ້ານ", "ຂີ້ ເຫຍື້ອ", "ຂີ້ ຮ້າຍ", "ຂີ້ ດື້", "ຂີ້ ອາຍ", "ດາວ ກະຈາຍ", "ກະຈາຍ ໄປ", "ກະຈາຍ ຂ່າວ", "ສີ ແດງ", "ສີ ສົ້ມ", "ສີ ເຫຼືອງ", "ສີ ຂຽວ", "ສີ ຟ້າ", "ສີ ນ້ຳ ເງິນ", "ສີ ມ່ວງ", "ສີ ບົວ", "ສີ ອອນ", "ສີ ນ້ຳ ຕານ", "ສີ ເທົາ", "ສີ ດຳ", "ສີ ຂາວ", "ສີ ຊົມພູ", "ສີ ອິດ", "ສີ ແສດ", "ສີ ມົ່ນ", "ສີ ຂີ້ ເຖົ່າ", "ສີ ຕັບ ໝູ", "ສີ ຄຳ", "ສີ ນ້ຳ ຄຳ", "ສີ ທອງ", "ສີ ກຸຫຼາບ", "ສີ ເງິນ", "ສີ ຄີມ", "ສີ ເບຈ", "ສີ ພີຊ", "ສີ ປະກາລັງ", "ສີ ກາກີ", "ຂຽວ ໝາກ ກອກ", "ຂຽວ ມິ້ນ", "ຂຽວ ໝາກ ນາວ", "ຟ້າ ອົມ ຂຽວ", "ນ້ຳ ເງິນ ເຂັ້ມ", "ມ່ວງ ອ່ອນ", "ແດງ ເຫຼົ້າ ແວງ", "ແດງ ເຂັ້ມ", "ບົວ ອ່ອນ", "ຂຽວ ອ່ອນ", "ຟ້າ ອ່ອນ", "ຟ້າ ເຂັ້ມ", "ແດງ ຈາງ", "ເຫຼືອງ ສົດ", "ແດງ ໝົ່ນ", "ອົມ ແດງ", "ອົມ ຟ້າ", "ອົມ ຂຽວ", "ຫຼາຍ ສີ", "ເສື້ອ ຫຼາຍ", "ເສື້ອ ລາຍ", "ສີ ຫຍັງ", "ມັກ ສີ", "ເປັນ ສີ", "ແມ່ນ ສີ", "ບົວ ກຸຫຼາບ", "ຫ້ວຍ ນ້ຳ", "ຊ່ອຍ ຂ້ອຍ", "ເປີດ ຫ້ອງ", "ປິດ ຫ້ອງ", "ຫ້ອງ ນອນ", "ຫ້ອງ ນ້ຳ", "ຫ້ອງ ການ", "ໂຮງ ໝໍ", "ປິວ ໄປ", "ໄປ ໄກ", "ອາບ ນ້ຳ ນຳ ກັນ", "ເບື່ອ ຫຼາຍ", "ເທື່ອ ນີ້", "ເທື່ອ ໜ້າ", "ເດືອນ ນີ້", "ເດືອນ ໜ້າ", "ສະຕິ ຫຼຸດ", "ຫຼາຍ ໃຈ", "ມ່ວນ ຫຼາຍ", "ຊ່ວຍ ແນ່", "ຊ່ວຍ ຂ້ອຍ", "ຖືກ ຫວຍ", "ຊື້ ຫວຍ", "ພໍ່ ຂ້ອຍ", "ພໍ່ ເຈົ້າ", "ພໍ່ ລາວ", "ພໍ່ ເຂົາ", "ແມ່ ຂ້ອຍ", "ແມ່ ເຈົ້າ", "ພໍ ແລ້ວ", "ພໍ ດີ", "ພໍ ໃຈ", "ຂອງ ໃໝ່", "ຊື້ ໃໝ່", "ພາ ກັນ", "ພໍ່ ແມ່", "ກັນ ໄປ", "ກິນ ຫຍັງ", "ມັກ ຫຍັງ", "ຫຍັງ ຫັ້ນ", "ເອົາ ຫຍັງ", "ຊື້ ຫຍັງ", "ເວົ້າ ຫຍັງ", "ແມ່ນ ຫຍັງ", "ຄິດ ຫຍັງ", "ມັກ ກິນ", "ນຳ ກັນ", "ເພິ່ນ ເດ", "ເຈົ້າ ເດ", "ໄປ ໂລດ", "ຈັ່ງ ຊັ້ນ ແຫຼະ", "ໃດ ກໍ ໄດ້", "ພວກ ເຮົາ", "ກ້ອນ ຫິນ", "ທີ່ ນີ້", "ສະບາຍ ດີ ບໍ", "ດີ ບໍ", "ເຮັດຫຍັງຢູ່ ຫັ້ນ", "ຢູ່ ຫັ້ນ", "ເຂົ້າ ລະ", "ນ້ຳ ກ້ອນ", "ກົນ ໄກ", "ໄປ ກ່ອນ", "ກິນ ກ່ອນ", "ມາ ກ່ອນ", "ນອນ ກ່ອນ", "ກ່ອນ ໜ້າ", "ກ່ອນ ນອນ", "ກ່ອນ ໄປ", "ເອົາ ອັນ ນີ້", "ອັນ ນີ້", "ມີ ແຟນ", "ຖ່ອມ ໂຕ", "ຖ່ອມ ຕົວ", "ຖົມ ດິນ", "ຖົມ ໜີ້", "ຖົມ ບ່ອນ ນີ້", "ບ່ອນ ນີ້", "ໃຊ້ ໜີ້", "ເປັນ ໜີ້", "ນ້ອງ ຊາຍ", "ນ້ອງ ສາວ", "ບໍ່ ເປັນ ຫຍັງ", "ເຮັດ ຫຍັງ", "ວ່າ ເຈົ້າ", "ໄປ ຊື້", "ເຮັດ ເພງ", "ເຄື່ອງ ຮຽນ", "ໂຮງ ຮຽນ", "ໄປ ນຳ ໃຜ", "ນ້ຳ ຂອງ ໃຜ", "ຂອງ ຂ້ອຍ", "ຂອງ ເພິ່ນ",
            "ວ່າ ຈັ່ງ ໃດ", "ນ້ຳ ຂອງ", "ກະ ຢ່າ", "ໄໝ້ ບໍ່", "ໄມ້ ໃໝ່", "ໃກ້ ຈະ", "ແຕ່ລະ ເທື່ອ", "ອອກ ມາ", "ອອກ ໄປ", "ອອກ ຈາກ", "ຈັ່ງ ວ່າ", "ເລື່ອງ ຈິງ", "ຄວາມ ຈິງ", "ຈັ່ງ ເຮັດ", "ແມ່ນ ໃຜ", "ຂັບ ລົດ ດີໆ", "ບໍ່ ໄດ້",
            "ຂາຍ ຂອງ", "ຂີ້ ໄງ່", "ຂ້ອຍ ໄປ", "ຊື່ ຫຍັງ", "ເຈົ້າ ຊື່", "ຂ້ອຍ ຊື່", "ກິນ ເຂົ້າ", "ເລີກ ວຽກ", "ອາບ ນ້ຳ", "ດຽວ ຈັກ ໜ້ອຍ", "ຈັກ ໜ້ອຍ", "ນິດ ໜ້ອຍ", "ແນວ ໃດ", "ຕອນ ໃດ", "ບ່ອນ ໃດ",
            "ຕອນ ນີ້", "ມື້ ນີ້", "ເຂົາ ເຈົ້າ", "ໃຊ້ ເງິນ", "ກິນ ຜັກ", "ຮອດ ບ້ານ", "ຢູ່ ໃສ", "ໄປ ໃສ", "ຢູ່ ບ້ານ",
            "ບໍ່ ຮູ້", "ບອກ ຂ້ອຍ", "ກຳລັງ ຈະ", "ກຳລັງ ຊິ", "ອະ ໂດຍ", "ລູກ ໃຜ", "ໄປ ນຳ", "ມາ ນຳ", "ຮັກ ເພິ່ນ",
            "ຄິດ ຮອດ", "ຂອບ ໃຈ", "ສະ ບາຍ", "ຂັບ ລົດ", "ກັບ ມາ", "ກັບ ບ້ານ", "ໂທ ຫາ", "ເຮັດ ວຽກ", "ຫຼິ້ນ ເກມ", "ລົມ ກັນ", "ນິດ ໜ້ອຍ", "ກິນ ຢາ", "ເປັນ ຫຍັງ",
            // Frank 2026-11-25 (hard sentences)
            "ເຂົ້າ ຂາວ", "ເສື້ອ ໂຕ", "ໃສ່ ບໍ່", "ຫາ ໝາ", "ນ້ຳ ໃນ", "ໃນ ໝໍ້", "ໜູ ໜີ", "ໜີ ໄປ", "ຫຼັງ ບ້ານ", "ຊື້ ໄຂ່",
            // From the Gemini review.
            "ເຂົ້າ ໃຈ", "ບໍ່ ເຂົ້າໃຈ", "ເຂົ້າໃຈ ບໍ່", "ເຂົ້າໃຈ ແລ້ວ", "ຄິດ ຫາ", "ຄຶດ ຮອດ", "ລໍ ຖ້າ", "ຖ້າ ກ່ອນ", "ຖ້າ ຂ້ອຍ", "ຖ້າ ແນ່", "ຢ່າ ຟ້າວ", "ຟ້າວ ໄປ", "ຟ້າວ ມາ", "ຈື່ ໄດ້", "ບໍ່ ຈື່", "ລືມ ແລ້ວ", "ຢ້ານ ວ່າ", "ບໍ່ ຢ້ານ", "ຄຽດ ໃຫ້", "ຢ່າ ຄຽດ", "ເຊື່ອ ຂ້ອຍ", "ບໍ່ ເຊື່ອ", "ສົນ ໃຈ", "ຕັດ ສິນ ໃຈ", "ດີ ໃຈ", "ເສຍ ໃຈ", "ຕົກ ໃຈ", "ຕັ້ງ ໃຈ", "ເກງ ໃຈ", "ຕາມ ໃຈ", "ເບິ່ງ ຫຍັງ", "ຟັງ ຫຍັງ", "ອ່ານ ຫຍັງ", "ຂຽນ ຫຍັງ", "ຖາມ ຫຍັງ", "ຫາ ຫຍັງ", "ໃສ່ ຫຍັງ", "ມີ ຫຍັງ", "ເລື່ອງ ຫຍັງ", "ອັນ ຫຍັງ", "ຍັງ ບໍ່", "ຍັງ ຊິ", "ຍັງ ຈະ", "ຍັງ ຢູ່", "ຍັງ ມີ", "ກິນ ຍັງ", "ນອນ ຍັງ", "ຕື່ນ ຍັງ", "ຮອດ ຍັງ", "ມາ ຍັງ", "ອາບນ້ຳ ຍັງ", "ເລີກວຽກ ຍັງ", "ອັນ ໃດ", "ມື້ ໃດ", "ຄົນ ໃດ", "ໂຕ ໃດ", "ຮ້ານ ໃດ", "ທາງ ໃດ", "ປານ ໃດ", "ບໍ່ ປານ ໃດ", "ສ່ຳ ໃດ", "ເຮັດ ໄດ້", "ໄປ ໄດ້", "ມາ ໄດ້", "ກິນ ໄດ້", "ນອນ ໄດ້", "ໃຊ້ ໄດ້", "ໄດ້ ບໍ່", "ໄດ້ ແລ້ວ", "ໄດ້ ຢູ່", "ເອົາ ໃສ່", "ໃສ່ ເສື້ອ", "ໃສ່ ໂສ້ງ", "ໃສ່ ເກີບ", "ໃສ່ ຖົງ", "ໃສ່ ນ້ຳກ້ອນ", "ມາ ແຕ່ ໃສ", "ໄປ ທາງ ໃສ", "ຕໍ່ ໄປ", "ຕໍ່ ໜ້າ", "ໝູ່ ຂ້ອຍ", "ນຳ ໝູ່", "ຊີ້ນ ໝູ", "ປີ້ງ ໝູ", "ກິນ ໝູກະທະ", "ໄປ ກັບ", "ເລາະ ຫຼິ້ນ", "ໄປ ເລາະ", "ຢູ່ ຊື່ໆ", "ຖາມ ຊື່ໆ", "ເວົ້າ ຊື່ໆ", "ເບິ່ງ ຊື່ໆ", "ກິນ ລ້າໆ", "ນ້ຳ ລ້າໆ", "ແຊບ ຫຼາຍ", "ແຊບ ບໍ່", "ແຊບ ໂພດ", "ຄັກ ຫຼາຍ", "ຄັກ ແທ້", "ຫຼາຍ ໂພດ", "ແພງ ໂພດ", "ດົນ ໂພດ", "ໄວ ໂພດ", "ຊ້າ ໂພດ", "ຫິວ ເຂົ້າ", "ອີ່ມ ແລ້ວ", "ເມື່ອຍ ຫຼາຍ", "ເຫງົາ ນອນ", "ງ່ວງ ນອນ", "ນອນ ຫຼັບ", "ນອນ ບໍ່ ຫຼັບ", "ຕື່ນ ແລ້ວ", "ຕື່ນ ນອນ", "ລຸກ ຂຶ້ນ", "ເຈັບ ຫົວ", "ເຈັບ ທ້ອງ", "ເປັນ ໄຂ້", "ເປັນ ຫວັດ", "ຫາ ໝໍ", "ຝົນ ຕົກ", "ແດດ ຮ້ອນ", "ອາກາດ ຮ້ອນ", "ອາກາດ ໜາວ", "ໄຟ ດັບ", "ໄຟ ມາ", "ແບັດ ໝົດ", "ເງິນ ໝົດ", "ໝົດ ແລ້ວ", "ໂອນ ເງິນ", "ຈ່າຍ ເງິນ", "ເກັບ ເງິນ", "ຝາກ ຊື້", "ຕອບ ແຊັດ", "ອ່ານ ແຊັດ", "ສົ່ງ ຮູບ", "ລຶບ ຮູບ", "ເບິ່ງ ໜັງ", "ຟັງ ເພງ", "ຮ້ອງ ເພງ", "ຊັກ ເຄື່ອງ", "ລ້າງ ຖ້ວຍ", "ຄົວ ກິນ", "ຕຳ ໝາກຮຸ່ງ", "ປີ້ງ ໄກ່", "ປີ້ງ ປາ", "ຈືນ ໄຂ່", "ຕົ້ມ ໄກ່", "ເຂົ້າ ໜຽວ", "ເຂົ້າ ປຽກ", "ເຂົ້າ ປຸ້ນ", "ກິນ ເຝີ", "ຊີ້ນ ດາດ", "ໝູ ກະທະ", "ກາເຟ ເຢັນ", "ນ້ຳ ປັ່ນ", "ພັນ ກີບ", "ແສນ ກີບ", "ລ້ານ ກີບ", "ດີ ກວ່າ", "ຫຼາຍ ກວ່າ", "ງາມ ຫຼາຍ", "ສູ້ໆ ເດີ້", "ຫຼິ້ນ ເກັ່ງ", "ສີ ໝົ່ນ", "ຫຼາຍ ສ່ຳ", "ຍັງ ບໍ່ໄດ້", "ບໍ່ໄດ້ ກິນ", "ເຂົ້າ ຊ້ຳ", "ເຄີຍ ເຫັນ", "ເຫັນ ບໍ່", "ປະຕິເສດ ບໍ່ໄດ້", "ບໍ່ໄດ້ ອີ່ຫຼີ", "ອີ່ຫຼີ ວ່າ", "ວ່າ ເກັ່ງ", "ຢ່າ ລືມ", "ລືມ ຊື້", "ຊື້ ແກງ", "ແກງ ນຳ", "ນຳ ເດີ້", "ຢ່າ ສຸ", "ສຸ ໄປ", "ໄປ ເຮັດ", "ເຮັດ ແນວ", "ແນວ ນັ້ນ", "ສີ ໝົ່ນ", "ຫຼິ້ນ ເກັ່ງ",
        });

        static HashSet<string> BuildPhrases(string[] rows)
        {
            var set = new HashSet<string>();
            foreach (string num in new[] { "ໜຶ່ງ", "ສອງ", "ສາມ", "ສີ່", "ຫ້າ", "ຫົກ", "ເຈັດ", "ແປດ", "ເກົ້າ", "ສິບ", "ຊາວ", "ຮ້ອຍ", "ພັນ" })
                foreach (string unit in new[] { "ໜ່ວຍ", "ໂຕ", "ຕົວ", "ຄົນ", "ອັນ", "ຫຼັງ", "ຄັນ", "ເທື່ອ", "ໂມງ", "ມື້", "ປີ", "ເດືອນ", "ອາທິດ", "ນາທີ", "ກີບ", "ບາດ", "ແກ້ວ", "ຈອກ", "ຈານ", "ຂວດ", "ເຫຼັ້ມ", "ຜືນ", "ລຳ" })
                    set.Add(num + "|" + unit);
            foreach (string r in rows)
            {
                var w = r.Split(' ').Select(Proper).ToArray();
                for (int i = 0; i + 1 < w.Length; i++) set.Add(w[i] + "|" + w[i + 1]);
            }
            return set;
        }

        /// <summary>How well <paramref name="word"/> fits after <paramref name="prev"/>: a known phrase, or a common pair.</summary>
        double Together(string prev, string word)
        {
            if (prev == null) return 0;
            if (Memory != null && Memory.RemovedPair(prev, word)) return 0;
            // A pair you taught outranks how often you picked a word elsewhere; built-in pairs come next. Pairs you
            // ranked: the closest ones a little more.
            if (Memory != null && Memory.HasPair(prev, word))
            {
                int rank = Memory.PairRank(prev, word);
                return 3.0 + (rank >= 0 ? Math.Max(0, 0.5 - 0.1 * rank) : 0);
            }
            if (Phrases.Contains(prev + "|" + word)) return 2.0;
            double used = Memory != null ? 0.6 * Math.Log(1 + Memory.PairUses(prev, word)) : 0;
            double follows = 0.3 * Math.Log(1 + lex.Follows(prev, word));
            // Together they make a real word (ນັກ + ດົນຕີ = ນັກດົນຕີ), even when the text lists count them as one word only.
            if (word != null && prev.Length + word.Length >= 4 && InDictionary(prev + word))
                follows = Math.Max(follows, Math.Min(1.5, 0.6 + 0.15 * Math.Log(1 + Frequency(prev + word))));
            return Math.Min(2.0, Math.Min(1.5, follows) + used);
        }

        /// <summary>
        /// How well <paramref name="word"/> fits the reading so far: the word before it (Together), and the two before
        /// it as they appear together in Lao text ("ມື້ນີ້ ໄປ" → ໃສ). Lets the whole sentence decide, not just pairs.
        /// </summary>
        double Fit(Step from, string word)
        {
            double fit = Together(from.Word, word);
            // The same word twice ("khao khao" ເຂົ້າ ເຂົ້າ → ເຂົ້າໆ) only for words Lao repeats; else read it another way (ເຂົ້າຂາວ).
            if (word != null && word == from.Word && !Repeats(word)) fit -= 2.0;
            // A sentence-end word whose plain form makes a common word with the one before it: that word is meant
            // ("don tee" is ດົນຕີ music, not ດົນ + the ending ຕີ້).
            if (word != null && from.Word != null && EndParticles.Contains(word))
            {
                string plain = new string(word.Where(ch => ch < '່' || ch > '໋').ToArray());
                if (plain != word && InDictionary(from.Word + plain) && Frequency(from.Word + plain) >= 500) fit -= 2.0;
            }
            // ມີ + ບໍ່ is a question at the end ("ມີບໍ່?"), never before a verb: "ມີບໍ່ໄປ" isn't Lao, it's ມິບໍ່ໄປ
            // ("j mi br pai ty" ເຈ້ມິບໍ່ໄປຕີ້, Frank).
            if (word != null && (from.Word == "ບໍ່" || from.Word == "ບໍ") && from.From != null && from.From.Word == "ມີ" && VerbsAfterNot.Contains(word))
                fit -= 2.5;
            else if (word != null && (from.Word == "ບໍ່" || from.Word == "ບໍ") && from.From != null && from.From.Word == "ມິ" && VerbsAfterNot.Contains(word))
                fit += 2.5;
            // ມິ comes after a person (ເຈ້ມິ, ມຶງມິ), not after ຈະ.
            if (word == "ມິ" && (from.Word == "ຈະ" || from.Word == "ກໍ" || from.Word == "ກະ")) fit -= 2.0;
            // "which" after a classifier / counted noun: ອັນໃດ, ຄົນໃດ, ມື້ໃດ, ບ່ອນໃດ (Frank: "me un dh br thuek" is
            // ມີອັນໃດບໍ່ຖືກ). ໄດ້ still wins where a verb follows it ("ຄົນໄດ້ຮັບ": its own word pairs carry it).
            if (word == "ໃດ" && from.Word != null && WhichAfter.Contains(from.Word)) fit += 2.0;
            // "khuen ni" is ຄືນນີ້ (tonight): ຂຶ້ນ + ນີ້ isn't Lao, however often a wrong pick taught it (Frank, 2026-12-02).
            if (from.Word == "ຂຶ້ນ" && word == "ນີ້") fit -= 3.0;
            // "nae num" is always ແນະນຳ (Frank): ແນ່ + ນຳ / ນ້ຳ isn't Lao, however often you use ແນ່ and ນຳ on their own.
            if (from.Word == "ແນ່" && word != null && (word.StartsWith("ນຳ", StringComparison.Ordinal) || word.StartsWith("ນ້ຳ", StringComparison.Ordinal))) fit -= 6.0;
            if (word != null && from.Word != null && from.From != null && from.From.Word != null)
            {
                int c = lex.Follows2(from.From.Word + " " + from.Word, word);
                if (c > 0) fit += Math.Min(1.2, 0.35 * Math.Log(1 + c));
            }
            return fit;
        }

        /// <summary>Classifiers and counted nouns that take ໃດ ("which"): ອັນໃດ, ຄົນໃດ, ມື້ໃດ.</summary>
        /// Not people (ຄົນ, ທ່ານ, ຜູ້): a verb often follows them ("ຄົນໄດ້ຮັບ"), and ຄົນໃດ is one tap away in the bar.
        static readonly HashSet<string> WhichAfter = new HashSet<string> { "ອັນ", "ໂຕ", "ຕົວ", "ມື້", "ບ່ອນ", "ແຫ່ງ", "ທາງ",
            "ເມືອງ", "ແຂວງ", "ປະເທດ", "ຫ້ອງ", "ສາຂາ", "ຢ່າງ", "ແບບ", "ຊະນິດ", "ເທື່ອ", "ຄັ້ງ", "ໜ່ວຍ", "ຄັນ", "ໃບ",
            "ຝ່າຍ", "ດ້ານ", "ເລື່ອງ", "ຂໍ້", "ບົດ", "ເຫຼັ້ມ", "ກຸ່ມ", "ຮ້ານ", "ລະດັບ", "ຄືນ", "ຕອນ", "ວັນ", "ເດືອນ", "ອາທິດ" };

        static readonly HashSet<string> VerbsAfterNot = new HashSet<string> { "ໄປ", "ມາ", "ກິນ", "ເຮັດ", "ເອົາ", "ເຫັນ", "ຮູ້", "ໄດ້",
            "ຢາກ", "ນອນ", "ຫຼິ້ນ", "ຊື້", "ຂາຍ", "ເວົ້າ", "ບອກ", "ຖາມ", "ຟັງ", "ເບິ່ງ", "ຮັກ", "ມັກ", "ຢູ່", "ເຂົ້າ", "ອອກ", "ກັບ", "ຕື່ນ", "ອາບ", "ຈ່າຍ",
            "ເລີ່ມ", "ຮຽນ", "ຂຽນ", "ອ່ານ", "ລໍ", "ຖ້າ", "ສົ່ງ", "ໂທ", "ຫາ", "ຈື່", "ລືມ", "ເຊື່ອ", "ສົນໃຈ", "ພໍໃຈ", "ຢ້ານ", "ລົມ" };

        static readonly HashSet<string> EndParticles = new HashSet<string> { "ຫວາ", "ຫວະ", "ແຫຼະ", "ນຶ", "ນື້", "ເບາະ", "ຕີ້" };

        /// <summary>Optional: words you yourself type in Lao (from your learned words) count extra.</summary>
        public Func<string, bool> YouUse;

        // The sound rules use about 20 text patterns; .NET keeps only 15 ready by default and rebuilt them on every
        // call (startup 8 s instead of under 1). Keep them all.
        static Karaoke() { if (System.Text.RegularExpressions.Regex.CacheSize < 64) System.Text.RegularExpressions.Regex.CacheSize = 64; }

        public Karaoke(Lexicon lex)
        {
            this.lex = lex;
            // Real words only: seen a few times, and with a vowel (the lexicon has some stray consonants and symbols).
            var lao = lex.All().Where(kv => kv.Value >= 3 && kv.Key.Length >= 2 && kv.Key.All(c => c >= '຀' && c <= '໿')
                                             && kv.Key.IndexOf('໌') < 0 && kv.Key.Any(c => Vowel.ContainsKey(c) || c == 'ອ' || c == 'ວ' || c == 'ຍ')
                                             && WellFormed(Proper(kv.Key))).ToList(); // impossible letter orders (ຊືໍ່) are typos
            // Chat words the news/Wikipedia lists happen to miss still count (as common words).
            int top = lao.Count > 0 ? lao.Max(kv => kv.Value) : 1000;
            var have = new HashSet<string>(lao.Select(kv => kv.Key));
            foreach (string w in ChatWords.Concat(Known.Values.SelectMany(v => v)).Concat(Phrases.SelectMany(p => p.Split('|'))))
                if (have.Add(w)) lao.Add(new KeyValuePair<string, int>(w, top / 4));
            // Common words the lists only have in two parts (ລຳ + ໂພງ = ລຳໂພງ): whole words too, as common as their
            // parts are together.
            var pairCount = new Dictionary<string, int>();
            foreach (var c in SplitCompounds())
                if (have.Add(c.Key)) { lao.Add(c); pairCount[c.Key] = c.Value; }
            // ຄັບ and ຈ້າ are Thai; Lao chat doesn't use them.
            lao.RemoveAll(kv => kv.Key.StartsWith("ຄັບ") || kv.Key == "ຈ້າ" || NotWords.Contains(kv.Key));
            if (lao.Count == 0) return;
            double maxLog = Math.Log(1 + lao.Max(kv => kv.Value));
            // Some lists spell ຳ as ໍ + າ (ນໍາ): one spelling, the proper ຳ.
            lao = lao.GroupBy(kv => Proper(kv.Key)).Select(g => new KeyValuePair<string, int>(g.Key, g.Sum(x => x.Value))).ToList();
            foreach (var kv in lao)
            {
                string latin = Romanize(kv.Key);
                if (latin.Length == 0) continue;
                string sound = LaoSound(kv.Key, false);
                string key = Key(sound);
                if (key.Length == 0) continue;
                List<Entry> list;
                if (!bySkeleton.TryGetValue(key, out list)) bySkeleton[key] = list = new List<Entry>();
                double weight = Math.Log(1 + kv.Value) / maxLog;
                if (kv.Key.IndexOf('ຣ') >= 0) weight *= 0.4; // ຣ: mostly foreign names / loan words
                if (kv.Key == "ພີ່") weight *= 0.3;
                if (kv.Key.Length == 2 && kv.Key[1] == 'ະ' && !SyllableWords.Contains(kv.Key)) weight *= 0.4;           // on its own Thai usage (Lao: ອ້າຍ / ເອື້ອຍ); ພີ່ນ້ອງ (cousins) is Lao
                if (ChatWords.Contains(kv.Key)) weight = Math.Max(weight, 0.95);
                int pc;
                var entry = new Entry { Word = kv.Key, Sound = sound, Fine = LaoSound(kv.Key, true), Weight = weight, Chat = ChatWords.Contains(kv.Key),
                                        Pair = pairCount.TryGetValue(kv.Key, out pc) ? pc : 0 };
                entry.FineWhole = Normalize(latin, true);
                realWords.Add(kv.Key);
                list.Add(entry);
                // also findable by how it sounds as one piece (typed joined), when that differs
                string wholeKey = Key(Normalize(latin, false));
                if (wholeKey.Length > 0 && wholeKey != key)
                {
                    List<Entry> wl;
                    if (!bySkeleton.TryGetValue(wholeKey, out wl)) bySkeleton[wholeKey] = wl = new List<Entry>();
                    wl.Add(entry);
                }
                if (!byRoman.TryGetValue(entry.Fine, out list)) byRoman[entry.Fine] = list = new List<Entry>();
                list.Add(entry);
            }
            StageTones();
            // Everyday words: chat words, what Frank taught, word pairs, the starter words.
            foreach (string w in ChatWords.Concat(Known.Values.SelectMany(v => v)).Concat(Phrases.SelectMany(p => p.Split('|')))
                                          .Concat(SeedWords.Lao.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)))
                if (!NotWords.Contains(w)) everyday.Add(Proper(w));
            // Pieces of longer words the news lists cut out (ກິ, ຄວາ, ສະ): far rarer alone than as the start of longer
            // words. Everyday words never count as pieces (ແມ່ starts ແມ່ນ and ແມ່ນ້ຳ, but is a word).
            foreach (var kv in lex.All())
            {
                if (kv.Value < 3 || kv.Key.Length < 2 || !kv.Key.All(ch => ch >= '\u0E80' && ch <= '\u0EFF') || everyday.Contains(kv.Key)) continue;
                long longer = 0;
                foreach (string w in lex.WithPrefix(kv.Key)) if (w != kv.Key) longer += lex.Frequency(w);
                if (kv.Value < 0.15 * longer) fragments.Add(kv.Key);
            }
        }

        readonly HashSet<string> everyday = new HashSet<string>();
        readonly HashSet<string> fragments = new HashSet<string>();
        Dictionary<string, List<string>> phrasesAfter;

        /// <summary>A word people use every day (taught, chat words, word pairs, the starter words).</summary>
        public bool IsEveryday(string w) { return everyday.Contains(w); }

        /// <summary>Only seen as a piece of longer words in the word lists (ກິ, ຄວາ), not a word to suggest.</summary>
        public bool IsFragment(string w) { return fragments.Contains(w); }

        /// <summary>Not a misspelling or old spelling (ຫນ, ໍາ, ກອ່ນ) and not a non-word.</summary>
        public bool IsCleanWord(string w)
        {
            // cut off mid-syllable: ends in a consonant + tone mark with no vowel (ແມ່ນ້ from ແມ່ນ້ຳ)
            int n = w.Length;
            if (n >= 2 && ToneMarks.IndexOf(w[n - 1]) >= 0 && w[n - 2] >= 'ກ' && w[n - 2] <= 'ຮ' && (n < 3 || "ເແໂໄໃ".IndexOf(w[n - 3]) < 0)) return false;
            return IsClean(w);
        }

        /// <summary>Words that go after <paramref name="w"/>: pairs you taught, then the built-in ones.</summary>
        public IEnumerable<string> PairsAfter(string w)
        {
            if (phrasesAfter == null)
            {
                var d = new Dictionary<string, List<string>>();
                foreach (string p in Phrases)
                {
                    var ab = p.Split('|');
                    List<string> l;
                    if (!d.TryGetValue(ab[0], out l)) d[ab[0]] = l = new List<string>();
                    l.Add(ab[1]);
                }
                phrasesAfter = d;
            }
            var result = new List<string>();
            if (Memory != null) result.AddRange(Memory.PairOrderOf(w));
            if (Memory != null)
                foreach (string p in Memory.AddedPairs().Concat(Memory.UsedPairList().OrderByDescending(kv => kv.Value).Select(kv => kv.Key)))
                    if (p.StartsWith(w + "|", StringComparison.Ordinal)) result.Add(p.Substring(w.Length + 1));
            List<string> built;
            if (phrasesAfter.TryGetValue(w, out built)) result.AddRange(built);
            return result.Where(b => Memory == null || !Memory.RemovedPair(w, b)).Distinct();
        }

        /// <summary>The words you ranked after <paramref name="w"/>, closest first.</summary>
        public IList<string> RankedAfter(string w) { return Memory != null ? Memory.PairOrderOf(w) : new string[0]; }

        /// <summary>The rest of real compounds that start with <paramref name="w"/> (ວຸ້ນ → ວາຍ from ວຸ້ນວາຍ), most common first.</summary>
        public IEnumerable<string> Continuations(string w)
        {
            var found = new Dictionary<string, int>();
            foreach (string c in lex.WithPrefix(w))
            {
                if (c.Length <= w.Length || lex.Frequency(c) < 3) continue;
                string rest = c.Substring(w.Length);
                if (realWords.Contains(rest) && !fragments.Contains(rest) && IsClean(c)) found[rest] = Math.Max(lex.Frequency(c), found.ContainsKey(rest) ? found[rest] : 0);
            }
            foreach (string c in everyday)
                if (c.Length > w.Length && c.StartsWith(w, StringComparison.Ordinal))
                {
                    string rest = c.Substring(w.Length);
                    if (realWords.Contains(rest) && !fragments.Contains(rest) && !found.ContainsKey(rest)) found[rest] = 1000;
                }
            return found.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key);
        }

        public bool Ready { get { return bySkeleton.Count > 0; } }

        /// <summary>
        /// For testing: the most common Lao words, each spelled the plain way (its rough karaoke), and where the
        /// converter ranks it for that spelling. Words it can't find from their own spelling are the hard ones.
        /// </summary>
        public List<string> Audit(int count)
        {
            var rows = new List<string>();
            var words = bySkeleton.Values.SelectMany(l => l).Where(e => IsClean(e.Word) && e.Word.Length >= 2)
                                  .GroupBy(e => e.Word).Select(g => g.First()).OrderByDescending(e => e.Weight).Take(count);
            foreach (var e in words)
            {
                string typed = Romanize(e.Word);
                if (typed.Length == 0) continue;
                var options = WordOptions(typed, null, 8);
                int rank = options.IndexOf(e.Word);
                rows.Add(e.Word + "\t" + typed + "\t" + rank + "\t" + e.Weight.ToString("0.00") + "\t" + string.Join(" ", options.Take(4)));
            }
            return rows;
        }

        /// <summary>
        /// Dictionary words the word lists only have in two parts (ລຳ + ໂພງ = ລຳໂພງ, loudspeaker), with how often the
        /// two parts appear together in Lao text: common words people type as two karaoke words ("lum phong").
        /// </summary>
        public List<KeyValuePair<string, int>> SplitCompounds(int minTogether = 20)
        {
            InDictionary("");
            var list = new List<KeyValuePair<string, int>>();
            foreach (string w in dictionary)
            {
                if (w.Length < 3 || !WellFormed(w) || lex.Frequency(w) > 0) continue;
                var parts = Segmenter.Words(w);
                if (parts.Count != 2) continue;
                int f = lex.Follows(parts[0], parts[1]);
                if (f >= minTogether) list.Add(new KeyValuePair<string, int>(w, f));
            }
            return list;
        }

        /// <summary>
        /// For testing: the most common two-part words, each typed as two karaoke words from its plain spelling
        /// ("lam phong"), and with "um" for ຳ ("lum phong"): does the converter give the word back? First row: totals.
        /// </summary>
        public List<string> AuditCompounds(int count)
        {
            var rows = new List<string>();
            int ok = 0, total = 0;
            foreach (var c in SplitCompounds().OrderByDescending(kv => kv.Value).Take(count))
            {
                var parts = Segmenter.Words(c.Key);
                string typed = Romanize(parts[0]) + " " + Romanize(parts[1]);
                var tries = new List<string> { typed };
                if (typed.Contains("am")) tries.Add(typed.Replace("am", "um"));
                foreach (string t in tries)
                {
                    double conf;
                    string got = Convert(t, out conf);
                    bool hit = got != null && got.Replace(" ", "") == c.Key;
                    total++;
                    if (hit) ok++;
                    rows.Add((hit ? "ok  " : "BAD ") + c.Key + "	" + t + "	" + got + "	" + c.Value);
                }
            }
            rows.Insert(0, ok + " / " + total + " two-part words typed as two karaoke words come back right");
            return rows;
        }

        /// <summary>
        /// A Lao word cut into syllables, roughly the way it's said (ສະຖານະການ → ສະ ຖາ ນະ ການ): a consonant followed by a
        /// vowel sign starts a syllable; one after the vowel ends it. ອ ວ ຍ right after the first consonant are vowels.
        /// </summary>
        public static List<string> Syllables(string w)
        {
            const string signs = "ະັາິີຶືຸູົໍຳຽ", tones = "່້໊໋";
            var list = new List<string>();
            var cur = new StringBuilder();
            bool hasInitial = false, hasVowel = false, hasFinal = false;
            Func<int, char> nextSound = j => { while (j < w.Length && tones.IndexOf(w[j]) >= 0) j++; return j < w.Length ? w[j] : ' '; };
            Action push = () => { if (cur.Length > 0) list.Add(cur.ToString()); cur.Clear(); hasInitial = hasVowel = hasFinal = false; };
            for (int i = 0; i < w.Length; i++)
            {
                char c = w[i];
                if (IsLeading(c))
                {
                    if (hasInitial) push();
                    cur.Append(c); hasVowel = true; continue;
                }
                if (IsConsonant(c))
                {
                    char n = nextSound(i + 1);
                    // ຫ before ງ ຍ ນ ມ ລ ວ (ຫວ່າງ, ຫຍັງ) and a consonant before ຼ are one initial sound
                    Action initial = () =>
                    {
                        cur.Append(c); hasInitial = true;
                        if (i + 1 < w.Length && (w[i + 1] == 'ຼ' || (c == 'ຫ' && IsSonorant(w[i + 1])))) cur.Append(w[++i]);
                    };
                    if (!hasInitial) { initial(); continue; }
                    // consonant + ວ before a vowel (ຄວາມ, ກວ່າ, ສວຍ is not: ວ is the vowel there)
                    if (c == 'ວ' && !hasVowel && cur.Length > 0 && IsConsonant(cur[cur.Length - 1]) && signs.IndexOf(n) >= 0 && n != 'ົ')
                    { cur.Append(c); continue; }
                    string sofar0 = cur.ToString();
                    bool startsNext = signs.IndexOf(n) >= 0 || n == 'ຼ' || (c == 'ຫ' && IsSonorant(n))
                                      || "ກງດນບມຍວອ".IndexOf(c) < 0           // only these end a Lao syllable
                                      || sofar0.EndsWith("ະ")                     // nothing follows ະ
                                      || ("ວອຍ".IndexOf(n) >= 0 && hasVowel && signs.IndexOf(nextSound(i + 2)) < 0 && nextSound(i + 2) != ' ' && IsConsonant(nextSound(i + 2)) && "ອວຍ".IndexOf(c) < 0); // ຮ + ວມ (ຮ່ວມ)
                    // ອ ວ ຍ with no vowel yet are the vowel itself (ກອນ, ສວນ, ເສຍ); after ື / ົ / ີ they finish it (ເສືອ, ຫົວ)
                    string sofar = cur.ToString();
                    if (!startsNext && !hasFinal && "ອວຍ".IndexOf(c) >= 0 && (!hasVowel || sofar.EndsWith("ື") || sofar.EndsWith("ົ") || sofar.EndsWith("ີ")))
                    { cur.Append(c); hasVowel = true; continue; }
                    if (startsNext || hasFinal || !hasVowel) { push(); initial(); continue; }
                    cur.Append(c); hasFinal = true; continue;
                }
                cur.Append(c);
                if (signs.IndexOf(c) >= 0) hasVowel = true;
            }
            push();
            return list;
        }

        /// <summary>
        /// For testing: the most common Lao words of 2–4 syllables typed the ways people type them, one karaoke word per
        /// syllable ("sa tha na kan"), all joined ("sathanakan"), and with a long a written "ar" ("sa tha na karn"):
        /// which come back wrong? First rows: totals.
        /// </summary>
        public List<string> AuditSyllables(int count)
        {
            var rows = new List<string>();
            int[] ok = new int[3], total = new int[3];
            string[] names = { "spaced", "joined", "ar" };
            var words = bySkeleton.Values.SelectMany(l => l).Where(e => IsClean(e.Word)).GroupBy(e => e.Word).Select(g => g.First())
                                  .Select(e => new { e.Word, e.Weight, Syl = Syllables(e.Word) })
                                  .Where(x => x.Syl.Count >= 2 && x.Syl.Count <= 4 && x.Word.IndexOf(' ') < 0).OrderByDescending(x => x.Weight).Take(count).ToList();
            foreach (var x in words)
            {
                var parts = x.Syl.Select(Romanize).ToList();
                if (parts.Any(p => p.Length == 0)) continue;
                var tries = new[]
                {
                    string.Join(" ", parts),
                    string.Concat(parts),
                    // "ar" only for the long a (າ): ການ "karn", but ບັນ stays "ban"
                    string.Join(" ", x.Syl.Select((sy, j) => sy.IndexOf('າ') >= 0 && sy.IndexOf('ະ') < 0 ? System.Text.RegularExpressions.Regex.Replace(parts[j], "^([^aeiou]*)a([nmkptg]+)$", "$1ar$2") : parts[j])),
                };
                for (int t = 0; t < 3; t++)
                {
                    if (t == 2 && tries[2] == tries[0]) continue;
                    double conf;
                    string got = Convert(tries[t], out conf);
                    bool hit = got != null && got.Replace(" ", "") == x.Word;
                    total[t]++;
                    if (hit) ok[t]++;
                    else rows.Add("BAD " + names[t] + "	" + x.Word + "	" + tries[t] + "	" + got + "	" + x.Weight.ToString("0.00"));
                }
            }
            for (int t = 2; t >= 0; t--) rows.Insert(0, names[t] + ": " + ok[t] + " / " + total[t] + " right");
            return rows;
        }

        /// <summary>For testing: how common a word is (0..1) and its shared tone-stage weight.</summary>
        public string Describe(string w)
        {
            var e = bySkeleton.Values.SelectMany(l => l).FirstOrDefault(x => x.Word == w);
            return e == null ? "(not in the word list)" : "weight " + e.Weight.ToString("0.00") + ", staged " + e.Staged.ToString("0.00") + ", tone " + e.Tone;
        }

        /// <summary>
        /// Words that differ only by tone mark and are about as common as each other share one weight, so the plain →
        /// ່ → ້ order decides when nothing around them does (phor: ພໍ); "pai num phor mae" still gives ພໍ່ແມ່, because
        /// ພໍ່ goes with ແມ່ in real Lao.
        /// </summary>
        void StageTones()
        {
            foreach (var g in bySkeleton.Values.SelectMany(l => l).GroupBy(e => Bare(e.Word)))
            {
                var list = g.ToList();
                double top = list.Max(e => e.Weight);
                foreach (var e in list)
                {
                    e.Tone = ToneRank(e.Word);
                    if (list.Count > 1 && e.Weight >= top - 0.2) e.Staged = top;
                }
            }
        }

        /// <summary>Karaoke spellings it knows (built-in and yours) that start with these letters and are longer (saba → sabai, sabaidee).</summary>
        public IEnumerable<string> SpellingsStartingWith(string prefix)
        {
            string p = prefix.ToLowerInvariant();
            var mine = Memory != null ? Memory.EditedSpellings().Concat(Memory.UsedSpellings().Select(kv => kv.Key)) : Enumerable.Empty<string>();
            return Known.Keys.Concat(mine).Where(s => s.Length > p.Length && s.IndexOf(' ') < 0 && s.StartsWith(p, StringComparison.Ordinal)).Distinct();
        }

        /// <summary>A karaoke spelling with known meanings ("kh", "brk").</summary>
        public bool IsKnownSpelling(string typed) { return IsKnown(typed.ToLowerInvariant()); }

        /// <summary>What you've taught it and how you use it (the Lao word map in Settings); null = built-in only.</summary>
        public LaoMemory Memory;

        /// <summary>The meanings of a spelling, usual one first: yours if you set them in the map, else built-in.</summary>
        bool TryKnown(string lower, out string[] known)
        {
            string[] mine = Memory != null ? Memory.MeaningsOf(lower) : null, builtIn;
            Known.TryGetValue(lower, out builtIn);
            if (mine == null)
            {
                // The built-in ones, minus those you said it doesn't mean ("Doesn't mean it", ✕ in the tree).
                known = builtIn != null && Memory != null ? builtIn.Where(w => !Memory.RemovedMeaning(lower, w)).ToArray() : builtIn;
                return known != null && known.Length > 0;
            }
            // Yours in your order, then the built-in ones you haven't taken out.
            known = mine.Concat((builtIn ?? new string[0]).Where(w => !mine.Contains(w) && !Memory.RemovedMeaning(lower, w))).ToArray();
            return known.Length > 0;
        }

        bool IsKnown(string lower) { string[] k; return TryKnown(lower, out k); }

        public string[] MeaningsFor(string spelling) { string[] k; return TryKnown(spelling.ToLowerInvariant(), out k) ? k : new string[0]; }
        public static IEnumerable<KeyValuePair<string, string[]>> BuiltInSpellings { get { return Known; } }
        public static IEnumerable<string> BuiltInPairs { get { return Phrases; } }
        public bool IsPair(string a, string b) { return Together(a, b) >= 2.0; }

        /// <summary>
        /// "ph" is the soft p (ຜ, ພ), never the hard ປ or ບ: "phor" is ພໍ່, not ບໍ່; "phom" ຜົມ, not ປ້ອມ.
        /// </summary>
        static bool BForP(string typed, string word)
        {
            // A plain "p" is ປ, or the soft ພ / ຜ ("par kun" ພາກັນ); ບ is typed "b" (br, bah, barn).
            string t = typed.ToLowerInvariant();
            return t.IndexOf('b') < 0 && System.Text.RegularExpressions.Regex.IsMatch(t, "p(?!h)") && word.IndexOf('ບ') >= 0
                   && word.IndexOf('ປ') < 0 && word.IndexOf('ພ') < 0 && word.IndexOf('ຜ') < 0;
        }

        /// <summary>
        /// A word typed with a plain "t" or "p" (no h) starts with ຕ / ປ, not the soft ທ ຖ / ພ ຜ (Frank: "tam" ຕາມ,
        /// "tor" ໂຕ, "pa" ປາ; th is ທ / ຖ and ph is ພ / ຜ). The one letter on its own is a shortcut (t ທີ່, p ໄປ), so it's
        /// left alone.
        /// </summary>
        static bool TForTh(string typed, string word)
        {
            string t = typed.ToLowerInvariant();
            if (t.Length < 2 || (t[0] != 't' && t[0] != 'p') || t[1] == 'h') return false;
            foreach (char ch in word)
            {
                if (ch >= '\u0EC0' && ch <= '\u0EC4') continue; // ເ ແ ໂ ໃ ໄ come before the consonant
                return t[0] == 't' ? ch == 'ທ' || ch == 'ຖ' : ch == 'ພ' || ch == 'ຜ';
            }
            return false;
        }

        static bool HardPForPh(string typed, string word)
        {
            return typed.IndexOf("ph", StringComparison.OrdinalIgnoreCase) >= 0 && (word.IndexOf('ປ') >= 0 || word.IndexOf('ບ') >= 0)
                   && word.IndexOf('ຜ') < 0 && word.IndexOf('ພ') < 0;
        }

        /// <summary>
        /// Long or short a, when you showed which: "ar" / "aa" is the long າ (par ພາ, war ຫວາ), "ah" at the end the
        /// short ະ / ັ (lah ລະ, nah ນະ).
        /// </summary>
        static double VowelLength(string typed, string word) { return VowelLengthOnly(typed, word) + OrSound(typed, word); }

        /// <summary>
        /// "or" before ng is the ອ sound, not the short ົ (Frank: khorng ຄ່ອງ / ຂອງ, khong ຄົງ). Plain "ong" stays free:
        /// people write it for both (song ສອງ, khong ຂອງ / ຄົງ).
        /// </summary>
        static double OrSound(string typed, string word)
        {
            string t = typed.ToLowerInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(t, "(?:or|r)ng")) return 0;
            return word.IndexOf('ົ') >= 0 && word.IndexOf('ອ') < 0 ? -1.5 : 0;
        }

        static double VowelLengthOnly(string typed, string word)
        {
            string t = typed.ToLowerInvariant();
            // Frank's -aih: ໄ / ໃ with ້ (daih ໄດ້, kaih ໃກ້, haih ໃຫ້)
            if (t.Length >= 4 && t.EndsWith("aih") && (word.StartsWith("ໄ") || word.StartsWith("ໃ")))
                return word.IndexOf('້') >= 0 ? 0.8 : -0.5;
            bool longA = System.Text.RegularExpressions.Regex.IsMatch(t, "a(r(?![aeiou])|a)"), shortA = t.EndsWith("ah");
            bool hasLong = word.IndexOf('າ') >= 0, hasShort = word.IndexOf('ະ') >= 0 || word.IndexOf('ັ') >= 0;
            // "phay" / "thay" / "nay": the open ເ (ເພ ເທ ເນ), not ພາຍ / ໄທ or ເ-ີ / ເ-ຍ (Frank).
            if (System.Text.RegularExpressions.Regex.IsMatch(t, "[bcdfghjklmnpqrstvwxz](aey|ay|ey)$"))
            {
                string b = new string(word.Where(ch => "່້໊໋".IndexOf(ch) < 0).ToArray());
                var last = System.Text.RegularExpressions.Regex.Match(b, "ເ(ຫ[ງຍນມລວ]|[ກ-ຮໜໝ])ຼ?(.*)$");
                if (last.Success && last.Groups[2].Value.Length == 0) return 0.6;          // ເນ
                if (b.EndsWith("າຍ") || b.Contains("ໄ") || b.Contains("ໃ")) return -1.0; // ນາຍ, ໄທ
                if (last.Success) return -0.6;                                             // ເນີ, ເນຍ
                return 0;
            }
            if (longA) return hasLong ? 0.5 : hasShort ? -0.8 : 0;
            if (shortA) return hasShort && !hasLong ? 0.5 : hasLong && !hasShort ? -0.5 : 0;
            return 0;
        }

        /// <summary>Tone stage: no mark 0, ່ 1, ້ 2, ໊ ໋ 3 (the last two mostly for expressions).</summary>
        static int ToneRank(string w)
        {
            if (w.IndexOf('໊') >= 0 || w.IndexOf('໋') >= 0) return 3;
            if (w.IndexOf('້') >= 0) return 2;
            return w.IndexOf('່') >= 0 ? 1 : 0;
        }

        static string Bare(string w) { return new string(w.Where(c => ToneMarks.IndexOf(c) < 0).ToArray()); }

        /// <summary>
        /// Ends in ກ ດ ບ (-k -t -p): formal Lao never puts a tone mark on it (ຕົດ, never ຕົ່ດ; ພັກ, ພາບ, ເຈັບ).
        /// Slang like ເລີ່ດ exists, but isn't offered.
        /// </summary>
        static bool DeadEnding(string w)
        {
            string b = Bare(w);
            return b.Length > 1 && "ກດບ".IndexOf(b[b.Length - 1]) >= 0;
        }

        /// <summary>
        /// A tone mark on a short open syllable (ນ່ະ, ກ້ະ, ຕິ່, ດຸ້): not formal Lao, but people may want it to express
        /// themselves, so it's offered, at the very end.
        /// </summary>
        static bool ToneOnShortOpen(string w)
        {
            string b = Bare(w);
            return ToneRank(w) > 0 && b.Length >= 2 && "ະິຶຸ".IndexOf(b[b.Length - 1]) >= 0;
        }

        /// <summary>Bonus for a meaning you've picked for this spelling before (a couple of times beats the usual one).</summary>
        double UseBonus(string lower, string word) { return Memory != null ? 0.5 * Math.Log(1 + Memory.Uses(lower, word)) : 0; }

        // The spelling → Lao word pairs behind recent conversions, to learn from the one you pick.
        readonly Dictionary<string, List<KeyValuePair<string, string>>> recent = new Dictionary<string, List<KeyValuePair<string, string>>>();
        readonly Dictionary<string, string> sourceOf = new Dictionary<string, string>();
        List<KeyValuePair<string, string>> phrasePairs, phraseAltPairs;

        /// <summary>You put this Lao in your text (a conversion you picked): learn which spelling meant which word, and which words went together.</summary>
        public void Remember(string lao)
        {
            if (Memory == null || string.IsNullOrEmpty(lao)) return;
            // The conversions it's made of: the longest ones in it (not the half-typed versions before them).
            var inIt = recent.Where(kv => kv.Key.Trim().Length > 0 && lao.IndexOf(kv.Key.Trim(), StringComparison.Ordinal) >= 0).ToList();
            foreach (var kv in inIt)
            {
                string key = kv.Key.Trim();
                if (inIt.Any(o => o.Key.Trim().Length > key.Length && o.Key.Trim().IndexOf(key, StringComparison.Ordinal) >= 0)) continue;
                string prev = null;
                foreach (var pair in kv.Value)
                {
                    if (pair.Value == null) { prev = null; continue; }
                    Memory.Learned(pair.Key, pair.Value);
                    sourceOf[pair.Value] = pair.Key.ToLowerInvariant();
                    if (prev != null) Memory.LearnedPair(prev, pair.Value);
                    prev = pair.Value;
                }
            }
            recent.Clear();
        }

        /// <summary>The spelling you typed for a Lao word you converted lately ("ຫຼາຍ" ← "lai"), or null.</summary>
        public string SpellingOf(string lao) { string s; return sourceOf.TryGetValue(lao, out s) ? s : null; }

        public void RememberSource(string spelling, string lao) { sourceOf[lao] = spelling.ToLowerInvariant(); }

        // Words by how they read in karaoke, exactly (ແຮງ, ແຫ່ງ, ແຫ້ງ all read "haeng").
        readonly Dictionary<string, List<Entry>> byRoman = new Dictionary<string, List<Entry>>();

        /// <summary>
        /// Lao words for one karaoke word you're typing, best fit after <paramref name="prev"/> first, plus the other
        /// tones of the best ones: "haeng" → ແຮງ, ແຫ່ງ, ແຫ້ງ, ແຮ້ງ…
        /// </summary>
        public List<string> WordOptions(string typed, string prev, int max)
        {
            // Each word's own score, and what you and the words around add to it.
            var own = new Dictionary<string, double>();
            var extra = new Dictionary<string, double>();
            var curated = new HashSet<string>();
            var common = new Dictionary<string, double>(); // how common each word is in print (0..1)
            Action<string, double, double> add = (w, sc, ex) =>
            {
                double old;
                if (!own.TryGetValue(w, out old) || sc > old) own[w] = sc;
                extra[w] = ex;
            };
            string lower = typed.ToLowerInvariant();
            string[] known;
            TryKnown(lower, out known);
            if (known != null)
                for (int o = 0; o < known.Length; o++)
                {
                    add(known[o], 6 - 0.5 * o, Together(prev, known[o]) + UseBonus(lower, known[o]));
                    curated.Add(known[o]);
                }
            string fine = Normalize(typed, true), skel = Key(Normalize(typed, false));
            List<Entry> cands;
            if (skel.Length > 0 && bySkeleton.TryGetValue(skel, out cands))
                foreach (var e in cands)
                {
                    double close = 1 - Distance(fine, e.FineWhole) / Math.Max(fine.Length, e.FineWhole.Length);
                    if (close < 0.6 || !IsClean(e.Word) || HardPForPh(lower, e.Word)) continue;
                    if (Memory != null && Memory.RemovedMeaning(lower, e.Word)) continue; // you said it doesn't mean this
                    double sc = 3 * close + 0.9 * e.Weight + (e.Chat ? 0.5 : 0) + (YouUse != null && YouUse(e.Word) ? 0.4 : 0) + VowelLength(lower, e.Word)
                                - (BForP(lower, e.Word) ? 1.2 : 0) - (TForTh(lower, e.Word) && (known == null || Array.IndexOf(known, e.Word) < 0) ? 1.2 : 0);
                    if (known != null && Array.IndexOf(known, e.Word) < 0) sc -= 1.5;
                    add(e.Word, sc, Together(prev, e.Word) + UseBonus(lower, e.Word));
                    double cw;
                    common[e.Word] = Math.Max(e.Weight, common.TryGetValue(e.Word, out cw) ? cw : 0);
                }
            // The other tones of the best two: real words just below them, spellings made up from the tone rules
            // after every real word.
            double floor = own.Count > 0 ? own.Values.Min() : 0;
            foreach (var top in own.OrderByDescending(kv => kv.Value + extra[kv.Key]).Take(2).ToList())
            {
                var tones = ToneVariants(top.Key);
                for (int t = 0; t < tones.Count; t++)
                    if (!own.ContainsKey(tones[t]))
                        add(tones[t], (IsRealWord(tones[t]) ? top.Value - 1.0 : floor - 1.0) - 0.05 * t,
                            Together(prev, tones[t]) + UseBonus(lower, tones[t]));
            }
            // Tones of one word go in their stages, plain → ່ → ້ (ພໍ, ພໍ່, ພໍ້), when they're about as common as each
            // other; a rare spelling (ສົງ next to ສົ່ງ) doesn't jump ahead. What you've picked before, or what fits the
            // word before, still comes first.
            Func<string, double> weight = w => { double v; return common.TryGetValue(w, out v) ? v : 0; };
            var final = new Dictionary<string, double>();
            foreach (var g in own.Keys.GroupBy(Bare))
            {
                double best = g.Max(w => own[w]), top = g.Max(weight);
                var staged = g.Where(w => !curated.Contains(w) && weight(w) >= top - 0.2).OrderBy(ToneRank).ToList();
                foreach (string w in g)
                {
                    int i = staged.IndexOf(w);
                    final[w] = (i >= 0 ? best - 0.05 * i : own[w]) + extra[w];
                }
            }
            return final.Where(kv => Memory == null || !Memory.RemovedMeaning(lower, kv.Key))
                        .OrderByDescending(kv => kv.Value - (ToneOnShortOpen(kv.Key) ? 100 : 0)).Select(kv => kv.Key).Take(max).ToList();
        }

        /// <summary>
        /// The same word with the other tones (ແຮງ → ແຫ່ງ, ແຫ້ງ, ແຮ້ງ…): real words that read the same in karaoke
        /// first, then the other tone marks and the high/low consonant (ຫ/ຮ, ຂ/ຄ, ໜ/ນ…) for a one-syllable word.
        /// </summary>
        public List<string> ToneVariants(string word)
        {
            var retoned = Retone(word).Where(v => v != word && !NotWords.Contains(v) && IsClean(v)).ToList(); // no made-up misspellings (ໄກ້)
            string latin = Romanize(word);
            List<Entry> same = null;
            if (latin.Length > 0) byRoman.TryGetValue(LaoSound(word, true), out same);
            var real = (same ?? new List<Entry>()).Where(e => e.Word != word && IsClean(e.Word)).OrderByDescending(e => e.Weight).ToList();
            var list = new List<string>();
            // Real words that are the same word with another tone (ແຫ່ງ, ແຫ້ງ), then other real words that read the
            // same (ເຂົ້າ → ຂ່າວ, ຂາວ), then the remaining tone spellings.
            list.AddRange(real.Where(e => retoned.Contains(e.Word)).OrderBy(e => ToneRank(e.Word)).Select(e => e.Word));
            list.AddRange(real.Where(e => !retoned.Contains(e.Word) && e.Weight >= 0.2).Select(e => e.Word));
            list.AddRange(retoned.Where(v => !list.Contains(v)));
            // Tone marks on short open syllables last of all.
            return list.Distinct().OrderBy(v => ToneOnShortOpen(v) ? 1 : 0).ToList();
        }

        readonly HashSet<string> realWords = new HashSet<string>();
        public bool IsRealWord(string w) { return realWords.Contains(w); }

        /// <summary>How often the word appears in the word lists (0 if not at all).</summary>
        public int Frequency(string w) { return lex.Frequency(w); }

        static HashSet<string> dictionary;

        /// <summary>
        /// In the Lao dictionaries (Google's Lao spelling list and the Ministry of Posts and Telecommunications
        /// dictionary, about 43,000 words): a real word, however rare. Many compounds aren't in them (ຫຼາຍກວ່າ).
        /// </summary>
        public static bool InDictionary(string w)
        {
            if (dictionary == null)
            {
                var d = new HashSet<string>();
                try
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("lao-dictionary.txt.gz"));
                    if (name != null)
                        using (var s = asm.GetManifestResourceStream(name))
                        using (var gz = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress))
                        using (var r = new System.IO.StreamReader(gz, System.Text.Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null) if (line.Length > 0 && line[0] != '#') d.Add(line);
                        }
                }
                catch { }
                dictionary = d;
            }
            return dictionary.Contains(w);
        }

        /// <summary>How often <paramref name="b"/> follows <paramref name="a"/> in the word lists.</summary>
        public int Follows(string a, string b) { return lex.Follows(a, b); }

        /// <summary>Not a misspelling or old/foreign spelling from the word lists (ກອ່ນ, ບ່ໍ, ຫນີ, ແຮ໋ງ, ຣ).</summary>
        // Not Lao words, though the word lists have them (pieces of longer words): never offered (Frank).
        static readonly HashSet<string> NotWords = new HashSet<string> { "ເຫ", "ເງ້" };

        static bool IsConsonant(char c) { return (c >= 'ກ' && c <= 'ຮ') || c == 'ໜ' || c == 'ໝ' || c == 'ໞ' || c == 'ໟ'; }

        /// <summary>
        /// Written the way Lao can be written at all: a vowel sign above or below sits on a consonant (not on another
        /// vowel sign: ຊືໍ່), a tone mark on a consonant or on such a vowel sign (not after າ, not twice), ຼ under a
        /// consonant, ເ ແ ໂ ໄ ໃ before a consonant, ໆ after something.
        /// </summary>
        public static bool WellFormed(string w)
        {
            const string onTop = "ິີຶືຸູັົໍ", tones = "່້໊໋";
            for (int i = 0; i < w.Length; i++)
            {
                char c = w[i], prev = i > 0 ? w[i - 1] : '\0';
                bool onConsonant = IsConsonant(prev) || prev == 'ຼ';
                if (onTop.IndexOf(c) >= 0 && !onConsonant) return false;
                if (tones.IndexOf(c) >= 0 && !onConsonant && onTop.IndexOf(prev) < 0) return false;
                if (c == 'ຼ' && !IsConsonant(prev)) return false;
                if ("ເແໂໄໃ".IndexOf(c) >= 0 && (i + 1 >= w.Length || !IsConsonant(w[i + 1]))) return false;
                if (c == 'ໆ' && i == 0) return false;
            }
            return true;
        }

        // ໃ is written in exactly these 30 syllables (Lao grammar book, 2022, ch. 13); every other one is ໄ. In Lao text
        // they are 99.7% of every ໃ (the rest are typos: ໃຫ່, ໃດ້, ໃໝ້…). The dictionary itself has typos (ໄຈ, ໄກ້, ໃກ),
        // so it can't decide.
        static readonly HashSet<string> MaiMuanBook = new HashSet<string>(
            "ໃກ້ ໃຂ່ ໃຂ້ ໃຄ ໃຄ່ ໃຄ້ ໃຈ ໃຈ້ ໃສ ໃສ່ ໃສ້ ໃຊ່ ໃຊ້ ໃຍ ໃດ ໃຕ ໃຕ້ ໃນ ໃບ ໃບ້ ໃຜ ໃຝ່ ໃພ້ ໃຫ້ ໃຮ່ ໃຫງ່ ໃຫຍ່ ໃໝ ໃໝ່ ໃຫຼ".Split(' '));

        // ໄ words that sound like a book ໃ syllable but are other words (the book: "the ໄ form can be a different real
        // word"): ໄຂ່ egg, ໄຂ້ fever, ໄໝ silk, ໄສ້ intestine, ໄຫ້ cry, ໄຕ້ torch / Taiwan, ໄຫຼ flow, ໄຄ, ໄຕ (ໄຕມາດ).
        static readonly HashSet<string> RealMaiMalai = new HashSet<string>("ໄຂ່ ໄຂ້ ໄໝ ໄສ້ ໄຫ້ ໄຕ້ ໄຫຼ ໄຄ ໄຕ".Split(' '));

        /// <summary>
        /// ໃ / ໄ by the book (Frank: follow the rules, not how people write online): ໃ only in the 30 syllables; ໄ in
        /// place of one of them is a typo (ໄຈ, ໄກ້, ໄສ, ໄຮ່) unless it's a different real word (ໄຂ່, ໄຫ້…), and only when
        /// writing it with ໃ gives a real word, so loanwords keep ໄ (ໄນລອນ, ໄວຣັດ).
        /// </summary>
        static bool MaiMalaiOk(string w)
        {
            if (w.IndexOf('ໃ') < 0 && w.IndexOf('ໄ') < 0) return true;
            var syls = Syllables(w);
            foreach (string syl in syls)
            {
                if (syl.Length < 2) continue;
                if (syl[0] == 'ໃ' && !MaiMuanBook.Contains(syl)) return false;
                if (syl[0] == 'ໄ' && !RealMaiMalai.Contains(syl) && MaiMuanBook.Contains("ໃ" + syl.Substring(1)))
                {
                    if (syls.Count == 1) return false;
                    string withMai = string.Concat(syls.Select(x => x == syl ? "ໃ" + x.Substring(1) : x));
                    if (InDictionary(withMai)) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// A Lao syllable ends only in ກ ງ ດ ນ ບ ມ ຍ ວ (loanwords also ສ ລ ຟ ຣ ຕ ປ, as in ແກັສ): a consonant like ຈ
        /// left over at the end (ມິຈ) is not Lao.
        /// </summary>
        static bool FinalsOk(string w)
        {
            if (w.Length < 2) return true;
            foreach (string syl in Syllables(w))
                if (syl.Length == 1 && "ຂຄຈຊຖທຜພຢຫຮໜໝ".IndexOf(syl[0]) >= 0) return false;
            return true;
        }

        static bool IsClean(string w)
        {
            if (NotWords.Contains(w)) return false;
            if (!WellFormed(w)) return false;
            if (!MaiMalaiOk(w)) return false;
            if (!FinalsOk(w)) return false;
            if (w.IndexOf('\u0ECA') >= 0 || w.IndexOf('\u0ECB') >= 0 || w.IndexOf('ຣ') >= 0) return false;
            if (w.Contains("ຫນ") || w.Contains("ຫມ") || w.Contains("ຫລ") || w.Contains("າະ")) return false;
            if (w.Contains("ັຍ")) return false; // old / foreign spelling of ໄ- (ຊັຍ for ໄຊ)
            if (ToneRank(w) > 0 && DeadEnding(w)) return false; // ພັ່ກ, ພ້າບ, ຕົ່ດ
            if (w.Length > 1 && "ຟຝ".IndexOf(Bare(w)[Bare(w).Length - 1]) >= 0) return false; // Lao words don't end in ຟ / ຝ
            if (w.Contains("ຳ່") || w.Contains("ຳ້")) return false;   // ນຳ້ for ນ້ຳ
            for (int i = 0; i + 1 < w.Length; i++)
            {
                bool tone = w[i] == '\u0EC8' || w[i] == '\u0EC9';
                if (tone && "ິີຶືຸູັົໍຼ".IndexOf(w[i + 1]) >= 0) return false; // tone mark before the vowel sign
                if (tone && i >= 2 && w[i - 1] == 'ວ' && w[i - 2] >= 'ກ' && w[i - 2] <= 'ຮ' && i + 1 < w.Length && w[i + 1] >= 'ກ' && w[i + 1] <= 'ຮ')
                    return false; // ມວ່ນ for ມ່ວນ
                if (tone && i >= 2 && w[i - 1] == 'ອ' && w[i - 2] >= 'ກ' && w[i - 2] <= 'ຮ' && "ເແໂ".IndexOf(w[i - 2]) < 0 && i + 1 < w.Length && w[i + 1] >= 'ກ' && w[i + 1] <= 'ຮ')
                    return false; // ກອ່ນ for ກ່ອນ
            }
            return true;
        }

        const string ToneMarks = "\u0EC8\u0EC9\u0ECA\u0ECB"; // ່ ້ ໊ ໋
        static readonly string[][] ClassPairs =
        {
            new[] { "ຂ", "ຄ" }, new[] { "ສ", "ຊ" }, new[] { "ຜ", "ພ" }, new[] { "ຝ", "ຟ" }, new[] { "ຖ", "ທ" }, new[] { "ຫ", "ຮ" },
            new[] { "ຫງ", "ງ" }, new[] { "ຫຍ", "ຍ" }, new[] { "ໜ", "ນ" }, new[] { "ໝ", "ມ" }, new[] { "ຫຼ", "ລ" }, new[] { "ຫວ", "ວ" },
        };

        static IEnumerable<string> Retone(string word)
        {
            string bare = new string(word.Where(c => ToneMarks.IndexOf(c) < 0).ToArray());
            int p = 0;
            while (p < bare.Length && "ເແໂໃໄ".IndexOf(bare[p]) >= 0) p++;
            if (p >= bare.Length || bare[p] < 'ກ' || bare[p] > 'ຮ' && bare[p] != 'ໜ' && bare[p] != 'ໝ') yield break;
            // The first consonant (two letters for ຫງ, ຫຼ…).
            string init = bare[p].ToString();
            foreach (var pair in ClassPairs)
                foreach (string c in pair)
                    if (c.Length > init.Length && string.CompareOrdinal(bare, p, c, 0, c.Length) == 0) init = c;
            if (init.Length == 2 && init[1] == 'ວ')
            {
                int k = p + 2;
                char after = k < bare.Length ? bare[k] : '\0';
                if (!IsDependentVowel(after)) init = init.Substring(0, 1); // ຫວຍ: ຫ + the vowel ວ
            }
            string rest = bare.Substring(p + init.Length);
            // One syllable only: no second leading vowel, no ະ inside, at most one more consonant (ອ ວ ຍ can be vowels).
            if (rest.Any(c => "ເແໂໃໄ".IndexOf(c) >= 0) || rest.IndexOf('ະ') >= 0 && rest.IndexOf('ະ') < rest.Length - 1) yield break;
            if (rest.Count(c => (c >= 'ກ' && c <= 'ຮ' && c != 'ອ' && c != 'ວ' && c != 'ຍ') || c == 'ໜ' || c == 'ໝ') > 1) yield break;
            // The tone mark goes after the vowel signs written above or below the consonant.
            int t = 0;
            while (t < rest.Length && "ິີຶືຸູັົໍຼ".IndexOf(rest[t]) >= 0) t++;
            var inits = new List<string> { init };
            foreach (var pair in ClassPairs)
            {
                if (pair[0] == init) inits.Add(pair[1]);
                else if (pair[1] == init) inits.Add(pair[0]);
            }
            // A dead syllable (ending in ກ ດ ບ) takes no tone mark: only its other consonant class.
            bool dead = rest.Length > 0 && "ກດບ".IndexOf(rest[rest.Length - 1]) >= 0;
            foreach (string i in inits)
                foreach (string tone in dead ? new[] { "" } : new[] { "", "\u0EC8", "\u0EC9" })
                    yield return bare.Substring(0, p) + i + rest.Substring(0, t) + tone + rest.Substring(t);
        }

        // ---------------- Lao script → rough Latin ----------------

        static readonly Dictionary<char, string> Initial = new Dictionary<char, string>
        {
            {'ກ',"k"},{'ຂ',"kh"},{'ຄ',"kh"},{'ງ',"ng"},{'ຈ',"j"},{'ສ',"s"},{'ຊ',"s"},{'ຍ',"ny"},{'ດ',"d"},{'ຕ',"t"},
            {'ຖ',"th"},{'ທ',"th"},{'ນ',"n"},{'ບ',"b"},{'ປ',"p"},{'ຜ',"ph"},{'ຝ',"f"},{'ພ',"ph"},{'ຟ',"f"},{'ມ',"m"},
            {'ຢ',"y"},{'ຣ',"r"},{'ລ',"l"},{'ວ',"w"},{'ຫ',"h"},{'ອ',""},{'ຮ',"h"},{'ໜ',"n"},{'ໝ',"m"},{'ໞ',"ng"},{'ໟ',"ny"},
        };
        static readonly Dictionary<char, string> Final = new Dictionary<char, string>
        {
            {'ກ',"k"},{'ງ',"ng"},{'ດ',"t"},{'ນ',"n"},{'ບ',"p"},{'ມ',"m"},{'ຍ',"y"},{'ວ',"w"},
        };
        static readonly Dictionary<char, string> Vowel = new Dictionary<char, string>
        {
            {'ະ',"a"},{'ັ',"a"},{'າ',"a"},{'ິ',"i"},{'ີ',"i"},{'ຶ',"u"},{'ື',"u"},{'ຸ',"u"},{'ູ',"u"},{'ົ',"o"},
            {'ໍ',"o"},{'ຽ',"ia"},{'ຳ',"am"},{'ເ',"e"},{'ແ',"ae"},{'ໂ',"o"},{'ໄ',"ai"},{'ໃ',"ai"},
        };
        static bool IsLeading(char c) { return c == 'ເ' || c == 'ແ' || c == 'ໂ' || c == 'ໄ' || c == 'ໃ'; }
        static bool IsDependentVowel(char c) { return Vowel.ContainsKey(c) && !IsLeading(c); }
        static bool IsSonorant(char c) { return "ງຍນມລວຣ".IndexOf(c) >= 0; }

        /// <summary>A rough Latin spelling of a Lao word (tones ignored; good enough to compare sounds).</summary>
        static string Romanize(string word)
        {
            var sb = new StringBuilder();
            string pending = null; // a leading vowel (ເ ແ ໂ ໄ ໃ) is written first but said after the consonant
            bool afterVowel = false, afterInitial = false;
            // The next letter that isn't a tone mark (ມ່ວນ: after ມ comes ວ).
            Func<int, char> sound = k => { while (k < word.Length && "່້໊໋".IndexOf(word[k]) >= 0) k++; return k < word.Length ? word[k] : '\0'; };
            // ວ is the vowel "ua" when a consonant comes after it (ສວຍ, ມ່ວນ, ຫວຍ), a consonant when a vowel does (ຄວາຍ, ຫວາ).
            Func<int, bool> uaAt = k => k < word.Length && word[k] == 'ວ' && !IsDependentVowel(sound(k + 1)) && sound(k + 1) != 'ອ';
            for (int i = 0; i < word.Length; i++)
            {
                char c = word[i];
                char next = i + 1 < word.Length ? word[i + 1] : '\0';
                // ົວ at the end of a syllable is "ua" (ຫົວ, ຕົວ), and so is ວ between two consonants.
                if (c == 'ົ' && sound(i + 1) == 'ວ' && !IsDependentVowel(sound(word.IndexOf('ວ', i) + 1)))
                {
                    sb.Append("ua"); i = word.IndexOf('ວ', i); afterVowel = true; afterInitial = false; continue;
                }
                if (c == 'ວ' && afterInitial && pending == null && uaAt(i)) { sb.Append("ua"); afterVowel = true; afterInitial = false; continue; }
                if (IsLeading(c)) { pending = Vowel[c]; afterVowel = false; continue; }
                if (c == 'ຼ') { sb.Append('l'); continue; } // subscript lo: a cluster (ຫຼ, ປຼ)
                if (Vowel.ContainsKey(c)) { sb.Append(Vowel[c]); afterVowel = true; afterInitial = false; continue; }
                if (Initial.ContainsKey(c))
                {
                    // ອ after a consonant is a vowel ("o"); ວ between consonant and final is "ua".
                    if (c == 'ອ' && (sb.Length > 0 || afterInitial) && !afterVowel && pending == null) { sb.Append('o'); afterVowel = true; afterInitial = false; continue; }
                    bool final = afterVowel && pending == null && !IsDependentVowel(next) && next != 'ອ' && Final.ContainsKey(c);
                    // -າຍ is "aiy" (Frank's spelling: ອ້າຍ "aiy", ຫາຍ), never "ay": the open ເ rule reads "-ay" as ເ.
                    if (final && c == 'ຍ' && sb.Length > 0 && sb[sb.Length - 1] == 'a') { sb.Append("iy"); afterVowel = false; afterInitial = false; continue; }
                    if (final) { sb.Append(Final[c]); afterVowel = false; afterInitial = false; continue; }
                    // ຫ before ງ ຍ ນ ມ ລ ວ only changes the tone: silent. Not before the vowel ວ (ຫວຍ "huay").
                    if (c == 'ຫ' && (IsSonorant(next) || next == 'ຼ') && !(next == 'ວ' && uaAt(i + 1))) continue;
                    sb.Append(Initial[c]);
                    if (next == 'ຼ') { sb.Append('l'); i++; }
                    if (pending != null)
                    {
                        // Vowels written around the consonant: ເ-ົາ "ao", ເ-ີ "oe", ເ-ຍ "ia", ເ-ືອ "uea".
                        string rest = new string(word.Substring(i + 1).Where(ch => "່້໊໋".IndexOf(ch) < 0).ToArray());
                        if (pending == "e" && rest.StartsWith("ົາ")) { sb.Append("ao"); i = word.IndexOf('າ', i + 1); }
                        else if ((pending == "e" || pending == "ae") && rest.StartsWith("ັ")) { sb.Append(pending); i = word.IndexOf('ັ', i + 1); }
                        else if (pending == "e" && rest.StartsWith("ິ")) { sb.Append("oe"); i = word.IndexOf('ິ', i + 1); }
                        else if (pending == "e" && rest.StartsWith("ີ")) { sb.Append("oe"); i = word.IndexOf('ີ', i + 1); }
                        else if (pending == "e" && rest.StartsWith("ືອ")) { sb.Append("ua"); i = word.IndexOf('ອ', i + 1); }
                        // ເ-ຍ with nothing after it is "ia" (ເສຍ "sia", ເມຍ "mia"), not the open ເ "se".
                        else if (pending == "e" && rest == "ຍ") { sb.Append("ia"); i = word.IndexOf('ຍ', i + 1); }
                        else sb.Append(pending);
                        pending = null;
                        afterVowel = true;
                        afterInitial = false;
                    }
                    else { afterVowel = false; afterInitial = true; }
                    continue;
                }
                // tone marks, ໆ, ໌ and anything else: no sound of their own
            }
            if (pending != null) sb.Append(pending);
            return sb.ToString();
        }

        // ---------------- comparing sounds ----------------

        /// <summary>
        /// One spelling for sounds people write several ways: kh/k/g → k, th/t/d → t, ph/p/b/bp → p, ch/j/c → j,
        /// x/z → s, ny/y → y, v → w, r inside a word → (a vowel sign, as in "krb"), doubled letters → one.
        /// </summary>
        /// <summary>Dev: how a spelling is heard (rough and fine sound, lookup key).</summary>
        internal static string Hear(string s) { return Normalize(s, false) + " / " + Normalize(s, true) + " / key " + Key(Normalize(s, false)); }

        // The sound rules' patterns, compiled once: Normalize runs a few hundred thousand times while the converter loads.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Text.RegularExpressions.Regex> rx =
            new System.Collections.Concurrent.ConcurrentDictionary<string, System.Text.RegularExpressions.Regex>();
        static string Rx(string s, string pattern, string replacement)
        {
            return rx.GetOrAdd(pattern, p => new System.Text.RegularExpressions.Regex(p, System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                     .Replace(s, replacement);
        }

        /// <summary>
        /// How a Lao word sounds, syllable by syllable (ບັນຫາ = ban + ha): each syllable heard on its own, so a sound
        /// at the start of a syllable (the h of ຫາ) isn't read as the end of the one before.
        /// </summary>
        static string LaoSound(string word, bool fine)
        {
            var syl = Syllables(word);
            if (syl.Count <= 1) return Normalize(Romanize(word), fine);
            var sb = new StringBuilder();
            foreach (string x in syl) sb.Append(Normalize(Romanize(x), fine));
            return sb.ToString();
        }

        /// <summary>The typed words between <paramref name="a"/> and <paramref name="b"/>, each heard on its own, joined.</summary>
        static string TypedSound(string s, List<bool> spaceBefore, int a, int b, bool fine)
        {
            var sb = new StringBuilder();
            int st = a;
            for (int k = a + 1; k <= b; k++)
                if (k == b || spaceBefore[k]) { sb.Append(Normalize(s.Substring(st, k - st), fine)); st = k; }
            return sb.ToString();
        }

        static string Normalize(string s, bool fine)
        {
            s = s.ToLowerInvariant();
            s = s.Replace("ck", "k"); // English-style k (phick ພິກ), not c (ຈ) + k
            // A consonant + "ay" / "ey" / "aey" ending a word is the open ເ (phay ເພ, thay ເທ, lolay ໂລເລ, tha lay ທະເລ);
            // "uay" is ວຍ (suay ສວຍ) and "aiy" is າຍ (ອ້າຍ). "aey" / "ey" alone is ເອ (ຂອງເອ້).
            s = Rx(s, "(?<=[bcdfghjklmnpqrstvwxz])(?:aey|ay|ey)(?![a-z])", "e");
            s = Rx(s, "(?<![a-z])(?:aey|ey)(?![a-z])", "e");
            // Vowel sounds chat writes many ways, by sound (Frank: suer = suea = seua = suar, all ເສືອ / ເສື້ອ):
            //   ເ-ືອ / ົວ "ua": uea, eua, uer, uar, uah, euer    ເ-ຍ "ia": iea, ier, iar, iah, and ie before a consonant
            s = Rx(s, "euea|uea|eua", "ua");
            s = Rx(s, "(?:eu|u)(?:er|ar|ah)(?![aeiou])", "ua");
            s = Rx(s, "i(?:ea|er|ar|ah)(?![aeiou])", "ia");
            s = Rx(s, "ie(?=[bcdfghjklmnpqrstvwxz])", "ia");
            //   ອ / ໂ "o" before ng: oang, oong (phoang = phong ໂພງ, Frank)
            s = Rx(s, "o(?:a|o)ng", "ong");
            // Vowels people spell several ways: dee = di, khoo = khu, bor = bo, der = de, laiy = lai, maen = men.
            // Exact form only: "aiy" / "ay" end in ຍ (ຊາຍ "saiy", ອ້າຍ "aiy") while plain "ai" is ໃ / ໄ (ໃສ "sai").
            if (fine) s = s.Replace("aiy", "ay");
            s = s.Replace("ua", "wa");
            s = Rx(s, "f+(?![aeiouy])", "p");
            s = Rx(s, "(?<=[aeiouy])[sz]+(?![aeiouy])", "t");
            // a final d is the same final ດ as t (khued = khuet = ຄຶດ, pid = pit = ປິດ)
            s = Rx(s, "(?<=[aeiouy])d(?![aeiouy])", "t");
            foreach (var p in new[] { new[] { "ee", "i" }, new[] { "ii", "i" }, new[] { "oo", "u" }, new[] { "ou", "u" }, new[] { "ue", "u" },
                                      new[] { "eu", "u" }, new[] { "ay", fine ? "ay" : "ai" }, new[] { "aa", "a" }, new[] { "ae", fine ? "q" : "e" }, new[] { "oe", "e" },
                                      new[] { "au", "ao" }, new[] { "aiy", "ai" }, new[] { "iy", "i" } })
                s = s.Replace(p[0], p[1]);
            // aw / ow / ew / iw end a syllable as ao / ao / eo / io (khaw ເຂົາ), but before a vowel the w starts the next
            // one: "sa wang" is read joined as "sawang" (ສະຫວ່າງ), not "saoang".
            s = Rx(s, "[ao]w(?![aeiou])", "ao");
            s = Rx(s, "ew(?![aeiou])", "eo");
            s = Rx(s, "iw(?![aeiou])", "io");
            s = s.Replace("ua", "wa");
            // "ar" / "or" / "er" at the end of a syllable are a long a / o / e, not an r sound ("par" ພາ, "war" ຫວາ).
            s = Rx(s, "([aoe])r(?![aeiou])", "$1");
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                char n = i + 1 < s.Length ? s[i + 1] : '\0';
                if (c < 'a' || c > 'z') continue;
                if (c == 'n' && n == 'g') { sb.Append('N'); i++; continue; }
                // fine: kh / th / ph / ny stay apart from k / t / p / y (still close, see Cost) so an exact spelling wins.
                if ((c == 'k' || c == 't' || c == 'p' || c == 'c') && n == 'h')
                {
                    sb.Append(c == 'c' ? 'j' : fine ? char.ToUpperInvariant(c) : c);
                    i++;
                    continue;
                }
                if (c == 'b' && n == 'p') { sb.Append('p'); i++; continue; }
                if (c == 'n' && n == 'y') { sb.Append(fine ? 'Y' : 'y'); i++; continue; }
                char m;
                switch (c)
                {
                    case 'g': case 'q': m = 'k'; break;
                    case 'd': m = fine ? 'D' : 't'; break;
                    case 'b': m = fine ? 'B' : 'p'; break;
                    case 'c': m = 'j'; break;
                    case 'x': case 'z': m = 's'; break;
                    case 'v': m = 'w'; break;
                    case 'r': m = sb.Length == 0 ? 'l' : 'o'; break; // "krb" = "kob"; a word-initial r is ລ/ຣ
                    case 'h': if (sb.Length > 0) continue; m = 'h'; break;
                    default: m = c; break;
                }
                if (sb.Length > 0 && sb[sb.Length - 1] == m) continue; // laai = lai, khobb = khob
                sb.Append(m);
            }
            return sb.ToString();
        }

        static bool IsVowel(char c) { return "aeiou".IndexOf(c) >= 0; }

        /// <summary>Every typed word in the span has a vowel (a syllable, not a shortcut like "ph", "kh", "br").</summary>
        static bool AllSyllables(string s, List<bool> spaceBefore, int a, int b)
        {
            int st = a;
            for (int k = a + 1; k <= b; k++)
                if (k == b || spaceBefore[k])
                {
                    bool vowel = false;
                    for (int j = st; j < k; j++) if (IsVowel(char.ToLowerInvariant(s[j]))) vowel = true;
                    if (!vowel) return false;
                    st = k;
                }
            return true;
        }

        /// <summary>How many separate vowel runs a typed word has ("idea" 2, "than" 1): one-run words can be a Lao syllable.</summary>
        static int VowelGroups(string w)
        {
            int n = 0;
            for (int i = 0; i < w.Length; i++) if (IsVowel(w[i]) && (i == 0 || !IsVowel(w[i - 1]))) n++;
            return n;
        }

        /// <summary>What words are looked up by: the consonant skeleton, or for a word with no consonants sounded
        /// (ອ້າຍ "ai", ອີກ "ik"…) its vowels.</summary>
        static string Key(string sound)
        {
            string skel = Skeleton(sound);
            return skel.Length > 0 ? skel : sound.Length > 0 ? "@" + sound : "";
        }

        // Spellings of the same consonant family cost little to swap (kh/k, th/t/d, ph/p/b, ny/y); others a full step.
        static double Cost(char a, char b)
        {
            if (a == b) return 0;
            foreach (string g in new[] { "kK", "tTD", "pPB", "yY", "au", "iy", "eq" }) // q = ແ (ae), close to ເ (e)
                if (g.IndexOf(a) >= 0 && g.IndexOf(b) >= 0) return 0.35;
            return 1;
        }

        /// <summary>Consonants only; y / w at the end of a syllable are vowels there (lay = lai, khaw = khao).</summary>
        static string Skeleton(string sound)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < sound.Length; i++)
            {
                char c = sound[i];
                if (IsVowel(c)) continue;
                if ((c == 'y' || c == 'w') && i > 0 && (i + 1 >= sound.Length || !IsVowel(sound[i + 1]))) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        static double Distance(string a, string b)
        {
            var d = new double[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + Cost(a[i - 1], b[j - 1]));
            return d[a.Length, b.Length];
        }

        // ---------------- converting a sentence ----------------

        /// <summary>
        /// The Lao for a karaoke sentence, or null if it doesn't look like karaoke Lao. <paramref name="confidence"/>
        /// is the share of words that matched well.
        /// </summary>
        /// <summary>
        /// Share of the typed words that are common English words ("see you tomorrow" = 1). Above about a half it's
        /// English, not karaoke Lao, and no Lao rewrite is offered.
        /// </summary>
        public double EnglishShare(string text)
        {
            var tokens = text.Split(new[] { ' ', ',', '.', '!', '?' }, StringSplitOptions.RemoveEmptyEntries)
                             .Where(w => w.All(c => c < 128 && char.IsLetter(c)) && !KeepAsTyped.Contains(w.ToLowerInvariant())).ToList();
            if (tokens.Count == 0) return 0.5; // only ok / lol-type words: can't tell
            int english = tokens.Count(w =>
            {
                string l = w.ToLowerInvariant();
                // A common English word counts as English even when it's also a karaoke spelling ("it", "see", "say"):
                // only the hand-picked ones Frank types as Lao (me, man, pen…) don't.
                if (LooksEnglishButLao.Contains(l)) return false;
                return lex.Frequency(l) >= 30;
            });
            return (double)english / tokens.Count;
        }

        public string Convert(string text, out double confidence)
        {
            string alternative;
            return Convert(text, out confidence, out alternative);
        }

        // Pet names (babii, baby…): a chat with someone you love, where "kh" (I) is the cute ເຂົາ, not ຂ້ອຍ.
        static readonly HashSet<string> PetNames = new HashSet<string> { "babii", "baby", "babe", "babi", "bii", "buii", "bb", "bby" };
        bool cute;

        // Consonant + ະ words that are real words in chat (the rest are mostly pieces of longer words: ພະ, ທະ…).
        static readonly HashSet<string> SyllableWords = new HashSet<string> { "ກະ", "ລະ", "ນະ", "ຈະ", "ອະ", "ຊະ", "ສະ", "ຄະ", "ເດະ" };
        bool afterNumber; // the phrase being read comes right after a number
        bool beforeRepeat; // a "2" follows the phrase: its last word is said twice (su2 = ສູ້ໆ)

        // Words Lao repeats with ໆ: before a "2" these are what's meant (su2 ສູ້ໆ, sue2 ຊື່ໆ, lar2 ລ້າໆ).
        static readonly HashSet<string> RepeatWords = new HashSet<string>
        {
            "ສູ້", "ຊື່", "ລ້າ", "ດີ", "ຫຼາຍ", "ຄັກ", "ງ່າຍ", "ໄວ", "ຊ້າ", "ຄ່ອຍ", "ເລື້ອຍ", "ຕ່າງ", "ໃກ້", "ໄກ", "ເບົາ", "ແຮງ",
            "ງາມ", "ຈິງ", "ນ້ອຍ", "ໃໝ່", "ດຽວ", "ແທ້", "ໄປ", "ມາ", "ເລັກ", "ຊ້າ", "ໄວ", "ອ່ອນ", "ແຂງ", "ຫວານ", "ແຊບ",
            "ທຸກ", // Frank: thouk2 = ທຸກໆ
        };

        /// <summary>A word Lao says twice with ໆ (ທຸກໆ, ຫຼາຍໆ): in the list above, or often written that way in Lao text.</summary>
        public bool Repeats(string w) { return w != null && (RepeatWords.Contains(w) || lex.Frequency(w + "ໆ") >= 50); }

        // Words that count things or time: after a number they're what's meant ("2py" 2 ປີ, "9mh" 9 ໂມງ).
        static readonly HashSet<string> CountWords = new HashSet<string>
        {
            "ປີ", "ໂມງ", "ມື້", "ເດືອນ", "ວັນ", "ອາທິດ", "ນາທີ", "ຊົ່ວໂມງ", "ຄົນ", "ອັນ", "ຕາ", "ເທື່ອ", "ກີບ", "ບາດ", "ໂຕ", "ຫຼັງ", "ກິໂລ", "ແມັດ",
            "ພັນ", "ໝື່ນ", "ແສນ", "ລ້ານ", "ຢວນ", "ໂດລາ", "ແກ້ວ", "ຈອກ", "ຖ້ວຍ", "ຈານ", "ຂວດ",
        };

        /// <summary>
        /// Also gives <paramref name="alternative"/>: the next most likely reading, with the one word it was least
        /// sure about read the other way (ຫວາ ↔ ວ່າ, ຂ້ອຍ ↔ ເຂົາ), or null if it was sure of every word.
        /// </summary>
        public string Convert(string text, out double confidence, out string alternative)
        {
            confidence = 0;
            alternative = null;
            if (!Ready || string.IsNullOrWhiteSpace(text)) return null;
            // ALL CAPS ("DAO KA JAI") is shouting, not a row of names: read it like lowercase.
            if (text.Count(char.IsLetter) >= 2 && text.Where(char.IsLetter).All(c => c >= 128 || char.IsUpper(c))) text = text.ToLowerInvariant();
            cute = text.Split(new[] { ' ', ',', '.', '!', '?', '~' }, StringSplitOptions.RemoveEmptyEntries).Any(w => PetNames.Contains(w.ToLowerInvariant().TrimEnd('2')));
            var parts = new List<string>();
            var pairs = new List<List<KeyValuePair<string, string>>>();
            List<KeyValuePair<string, string>> altPairs = null;
            int matched = 0, total = 0, altPart = -1;
            string altText = null;
            double altMargin = double.PositiveInfinity;
            // Letters and spaces are karaoke; anything else (punctuation, digits, emoji) is kept as is and splits
            // the text into phrases.
            int i = 0;
            while (i < text.Length)
            {
                if (char.IsLetter(text[i]) || text[i] == ' ')
                {
                    int start = i;
                    while (i < text.Length && (char.IsLetter(text[i]) || text[i] == ' ')) i++;
                    string phrase = text.Substring(start, i - start);
                    int m, t;
                    string alt;
                    double margin;
                    phrasePairs = phraseAltPairs = null;
                    afterNumber = start > 0 && (char.IsDigit(text[start - 1]) || (start > 1 && text[start - 1] == ' ' && char.IsDigit(text[start - 2])));
                    beforeRepeat = i < text.Length && text[i] == '2' && (i + 1 >= text.Length || !char.IsDigit(text[i + 1])) && !phrase.EndsWith(" ");
                    string converted = ConvertPhrase(phrase, out m, out t, out alt, out margin);
                    if (start > 0 && char.IsDigit(text[start - 1]) && converted.Length > 0 && TextBuffer.IsThaiLao(converted[0]))
                    {
                        converted = " " + converted;
                        if (alt != null) alt = " " + alt;
                    }
                    parts.Add(converted);
                    pairs.Add(phrasePairs ?? new List<KeyValuePair<string, string>>());
                    if (alt != null && margin < altMargin) { altMargin = margin; altPart = parts.Count - 1; altText = alt; altPairs = phraseAltPairs; }
                    matched += m;
                    total += t;
                    // Chat shorthand: a 2 right after a word repeats it, written ໆ in Lao ("lai2" = ຫຼາຍໆ).
                    if (i < text.Length && text[i] == '2' && (i + 1 >= text.Length || !char.IsDigit(text[i + 1])) && !phrase.EndsWith(" "))
                    {
                        parts.Add("ໆ");
                        pairs.Add(new List<KeyValuePair<string, string>>());
                        i++;
                    }
                }
                else
                {
                    parts.Add(text[i++].ToString());
                    pairs.Add(new List<KeyValuePair<string, string>>());
                }
            }
            if (total == 0) return null;
            confidence = (double)matched / total;
            // Remember how each reading came about, to learn from the one you pick (Remember).
            if (recent.Count > 40) recent.Clear();
            Func<List<List<KeyValuePair<string, string>>>, List<KeyValuePair<string, string>>> flat = ps =>
            {
                var all = new List<KeyValuePair<string, string>>();
                foreach (var p in ps) { all.AddRange(p); all.Add(new KeyValuePair<string, string>("", null)); }
                return all;
            };
            string result = QuestionEnding(string.Concat(parts));
            recent[result] = flat(pairs);
            if (altPart >= 0 && altMargin < 3.0)
            {
                var other = new List<string>(parts);
                other[altPart] = altText;
                alternative = QuestionEnding(string.Concat(other));
                if (alternative == result) alternative = null;
                if (altPairs != null && alternative != null)
                {
                    var otherPairs = new List<List<KeyValuePair<string, string>>>(pairs);
                    otherPairs[altPart] = altPairs;
                    recent[alternative] = flat(otherPairs);
                }
            }
            return result;
        }

        /// <summary>
        /// The question word at the end of a sentence (textbook ch. 5): ບໍ່ when the question has no other negative
        /// (ກິນເຂົ້າແລ້ວບໍ່), ບໍ when it already has ບໍ່ (ເຈົ້າບໍ່ໄປບໍ).
        /// </summary>
        static string QuestionEnding(string text)
        {
            if (text == null || text.IndexOf("ບໍ", StringComparison.Ordinal) < 0) return text;
            return System.Text.RegularExpressions.Regex.Replace(text, "(^|[.!?\\n])([^.!?\\n]*?)ບໍ(່?)(?=\\s*(?:[.!?\\n]|$))", m =>
            {
                bool negative = m.Groups[2].Value.Contains("ບໍ່");
                // Frank (2026-12-02): right after ແລ້ວ it's ບໍ ("has it happened yet?"): ກິນເຂົ້າແລ້ວບໍ?, ມັນດີແທ້ແລ້ວບໍ?;
                // elsewhere ບໍ່: ເຈົ້າເຄີຍກິນບໍ່?
                bool afterLaew = m.Groups[2].Value.TrimEnd().EndsWith("ແລ້ວ", StringComparison.Ordinal);
                return m.Groups[1].Value + m.Groups[2].Value + (negative || afterLaew ? "ບໍ" : "ບໍ່");
            });
        }

        sealed class Step
        {
            public double Score;
            public Step From;       // the reading before this word (null at the start)
            public int Start, End;  // this word's letters
            public string Word;     // Lao word for the piece ending here (null = kept as typed)
            public bool Matched;
        }

        // Readings kept per position: not just the best one, so a word pair can still win later ("hg" → ຫ້ອງ alone,
        // but "hg hn" → ໂຮງຮຽນ).
        const int Beam = 12;

        /// <summary>Dev: when set, the best readings of the last phrase with their scores.</summary>
        internal List<string> Explain;

        static void Offer(List<Step> at, Step st)
        {
            // One reading per last two words (the best), the best few overall: "ມີ ບໍ່" and "ມິ ບໍ່" both stay, so the
            // word after can still choose ("ມິບໍ່ໄປ").
            string before = st.From != null ? st.From.Word : null;
            int same = at.FindIndex(x => x.Word == st.Word && (x.From != null ? x.From.Word : null) == before);
            if (same >= 0) { if (at[same].Score >= st.Score) return; at.RemoveAt(same); }
            if (at.Count >= Beam && at[at.Count - 1].Score >= st.Score) return;
            int k = 0;
            while (k < at.Count && at[k].Score >= st.Score) k++;
            at.Insert(k, st);
            if (at.Count > Beam) at.RemoveAt(at.Count - 1);
        }

        string ConvertPhrase(string phrase, out int matched, out int tokens, out string alternative, out double margin)
        {
            matched = 0;
            alternative = null;
            margin = double.PositiveInfinity;
            // Letters without spaces, and where the spaces were (a Lao word usually lines up with them).
            var letters = new StringBuilder();
            var spaceBefore = new List<bool>();
            bool sawSpace = false;
            foreach (char c in phrase)
            {
                if (c == ' ') { sawSpace = true; continue; }
                letters.Append(c);
                spaceBefore.Add(sawSpace || letters.Length == 1);
                sawSpace = false;
            }
            string s = letters.ToString();
            int n = s.Length;
            tokens = phrase.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Count(w => !KeepAsTyped.Contains(w.ToLowerInvariant()));
            if (n == 0) return phrase;
            Func<int, bool> boundary = k => k == 0 || k == n || spaceBefore[k];
            int allWords = phrase.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length; // chat words (ok) too
            // Where a sentence-ending word (ຫວາ, ບໍ) can be: the end, or right before a name or "babii" ("kin khao la war
            // babii kh huk babii": the question ends at "war").
            var endsHere = new bool[n + 1];
            endsHere[n] = true;
            for (int k = 1; k < n; k++)
            {
                if (!spaceBefore[k]) continue;
                int e = k + 1;
                while (e < n && !spaceBefore[e]) e++;
                string next = s.Substring(k, e - k);
                endsHere[k] = KeepAsTyped.Contains(next.ToLowerInvariant()) || (char.IsUpper(next[0]) && !IsKnown(next.ToLowerInvariant()));
            }

            // Best ways to read the letters as Lao words (dynamic programming over where words start and end).
            var best = new List<Step>[n + 1];
            for (int k = 0; k <= n; k++) best[k] = new List<Step>();
            best[0].Add(new Step { Score = 0 });
            for (int a = 0; a < n; a++)
            {
                if (best[a].Count == 0) continue;
                for (int b = a + 1; b <= Math.Min(n, a + MaxLetters); b++)
                {
                    string piece = s.Substring(a, b - a);
                    string lower = piece.ToLowerInvariant();
                    int spacesInside = Enumerable.Range(a + 1, b - a - 1).Count(k => spaceBefore[k]);
                    // several typed words: each heard on its own ("ban ha" is ban + ha, not "banha" with the h lost)
                    string sound = spacesInside > 0 ? TypedSound(s, spaceBefore, a, b, false) : Normalize(piece, false);
                    string fineSound = spacesInside > 0 ? TypedSound(s, spaceBefore, a, b, true) : Normalize(piece, true);
                    string skel = Key(sound);
                    bool wholeWord = boundary(a) && boundary(b) && spacesInside == 0;
                    // A Lao word should line up with where you put spaces; splitting inside a typed word ("khobjai")
                    // or joining across a space ("sa bai") is allowed but costs a little.
                    double align = (boundary(a) ? 0 : -1.0) + (boundary(b) ? 0 : -1.0) - 0.12 * spacesInside;
                    // ບໍ (question) ends a question; ບໍ່ (not) comes before what it negates. Same sound.
                    // "wa" ending a sentence is the teasing ຫວາ ("pai num phern wa"), inside it ວ່າ ("kh khit wa…").
                    bool end = endsHere[b];
                    Func<string, double> endRule = w => w == "ບໍ" ? (end ? 0.3 : -0.6) : w == "ບໍ່" ? (end ? 0 : 0.3)
                                                      : w == "ຫວາ" || w == "ຫວະ" || w == "ແຫຼະ" || w == "ນຶ" || w == "ນື້" || w == "ເບາະ" || w == "ຕີ້" ? (end ? 1.2 : -1.2)
                                                      : w == "ວ່າ" && end ? -0.6 : 0 // ວ່າ (that / said) goes before what's said
                                                      // "y" at the end asks "what?" (Frank): ຫຍັງ; ຍັງ (yet) there only after ແລ້ວ / ເຂົ້າ (pairs below)
                                                      + (w == "ຫຍັງ" && end ? 0.8 : w == "ຍັງ" && end ? -0.6 : 0);
                    string[] known = null;
                    bool isKnown = wholeWord && TryKnown(lower, out known);
                    List<Entry> cands;
                    bool tooShort = piece.Length < 2 && !wholeWord;
                    if (!tooShort && skel.Length > 0 && bySkeleton.TryGetValue(skel, out cands))
                        foreach (var e in cands)
                        {
                            if (Memory != null && Memory.RemovedMeaning(lower, e.Word)) continue; // you said it doesn't mean this
                            if (!IsClean(e.Word)) continue; // old spellings (ຣະຫວ່າງ, ຫນ້າ) are never the reading
                            string eFine = spacesInside > 0 ? e.Fine : e.FineWhole; // spaced: by syllable; joined: as one piece
                            double dist = Distance(fineSound, eFine);
                            double close = 1 - dist / Math.Max(fineSound.Length, eFine.Length);
                            if (close < 0.4) continue;
                            double you = YouUse != null && YouUse(e.Word) ? 0.4 : 0;
                            if (e.Chat) you += 0.5;
                            if (e.Word == "ເດີ້") you += 0.15; // "der": the chat spelling (ເດີ້) over ເດີ
                            you += endRule(e.Word);
                            // A spelling with known meanings ("jao") means one of them, not some other word.
                            if (isKnown && Array.IndexOf(known, e.Word) < 0) you -= 1.5;
                            // how often you picked this word for this spelling: only for whole typed words, not for letters
                            // inside one ("ma" in "samakhom" is not your ມາ: that split it into ໃສ + ມາ + ຄອມ)
                            if (boundary(a) && boundary(b)) you += UseBonus(lower, e.Word);
                            if (HardPForPh(lower, e.Word)) you -= 3;
                            if (ToneOnShortOpen(e.Word)) you -= 3; // never picked for a sentence; still offered as an option
                            if (BForP(lower, e.Word)) you -= 1.2;
                            if (TForTh(lower, e.Word) && !(isKnown && Array.IndexOf(known, e.Word) >= 0)) you -= 1.2; // taught ones stay (tiew ທ່ຽວ)
                            you += VowelLength(lower, e.Word);
                            // One Lao word typed as several karaoke words ("lum phong" ລຳໂພງ): more the more often its parts go together.
                            if (spacesInside > 0 && boundary(a) && boundary(b) && close >= 0.85 && e.Word.Length >= 4)
                                you += (1.0 + (e.Pair > 0 ? Math.Min(3.6, 0.42 * Math.Log(1 + e.Pair)) : Math.Min(4.0, 4.6 * e.Weight)))
                                       * Math.Min(spacesInside, 3); // "sa tha na karn" ສະຖານະການ beats four short spellings
                            // Sounds exactly like what was typed, and a real common word: it beats short taught spellings
                            // read one by one (Frank: "sa som" ສະສົມ, "pa man" ປະມານ).
                            if (spacesInside > 0 && boundary(a) && boundary(b) && close >= 0.99 && e.Weight >= 0.45 && AllSyllables(s, spaceBefore, a, b))
                                you += 1.5 * Math.Min(spacesInside, 3); // not over shortcuts with no vowel ("ph wa" is ເພິ່ນຫວາ)
                            if (a == 0 && afterNumber && CountWords.Contains(e.Word)) you += 1.5;
                            if (b == n && beforeRepeat && Repeats(e.Word)) you += 1.0;
                            // Worth more the more letters it explains well, minus a cost per word, so a few good
                            // long words beat many tiny ones.
                            double common = e.Staged >= 0 ? e.Staged - 0.08 * e.Tone : e.Weight;
                            double own = piece.Length * (close - 0.45) * 1.5 + 0.9 * common + you + align - 0.8;
                            foreach (var from in best[a])
                                Offer(best[b], new Step { Score = from.Score + own + Fit(from, e.Word), From = from, Start = a, End = b, Word = e.Word, Matched = close >= 0.6 });
                        }
                    // Known spellings of several typed words that make one Lao word ("ka jai" ກະຈາຍ).
                    string[] multi;
                    if (spacesInside > 0 && spacesInside <= 3 && boundary(a) && boundary(b))
                    {
                        var spaced = new System.Text.StringBuilder();
                        for (int k = a; k < b; k++) { if (k > a && spaceBefore[k]) spaced.Append(' '); spaced.Append(char.ToLowerInvariant(s[k])); }
                        string key = spaced.ToString();
                        if (TryKnown(key, out multi))
                            for (int o = 0; o < multi.Length; o++)
                            {
                                // One known word for several typed ones ("juk ka jy" ຈັກກະຈີ້) beats reading them one by one.
                                double own = 2.4 * (spacesInside + 1) + 0.6 * piece.Length + 2.0 - 0.5 * o + UseBonus(key, multi[o]);
                                foreach (var from in best[a])
                                    Offer(best[b], new Step { Score = from.Score + own + Fit(from, multi[o]), From = from, Start = a, End = b, Word = multi[o], Matched = true });
                            }
                    }
                    // Spellings with known meanings, typed as a word of their own ("kh", "brk", "hg").
                    if (isKnown)
                        for (int o = 0; o < known.Length; o++)
                        {
                            // "i love u": a one-letter shortcut right after an English word is English too.
                            if (piece.Length == 1 && best[a][0].Word == null && best[a][0].From != null
                                && EnglishBefore.Contains(s.Substring(best[a][0].Start, best[a][0].End - best[a][0].Start).ToLowerInvariant())) break;
                            // The first meaning is the usual one; the meaning you yourself use helps a little.
                            double own = 2.4 + 0.6 * piece.Length - 0.5 * o + endRule(known[o]) + (YouUse != null && YouUse(known[o]) ? 0.3 : 0) + UseBonus(lower, known[o]);
                            if (a == 0 && afterNumber && CountWords.Contains(known[o])) own += 1.5;
                            if (b == n && beforeRepeat && Repeats(known[o])) own += 1.6;
                            if (cute && lower == "kh" && known[o] == "ເຂົາ") own += 0.8;
                            foreach (var from in best[a])
                                Offer(best[b], new Step { Score = from.Score + own + Fit(from, known[o]), From = from, Start = a, End = b, Word = known[o], Matched = true });
                        }
                    // A whole typed word nothing matches stays as typed (an English word, a name).
                    if (wholeWord)
                    {
                        // Chat words people leave in English (ok, lol, haha…) stay as typed.
                        // So do longer common English words in a mixed message ("kh h coding com noi").
                        bool english = (!isKnown || EnglishToo.Contains(lower)) && !LooksEnglishButLao.Contains(lower)
                                       && (piece.Length >= 5 && lex.Frequency(lower) >= 30 || piece.Length == 4 && (allWords <= 1 || VowelGroups(lower) >= 2) && lex.Frequency(lower) >= 400);
                        // Frank: in a Lao sentence long English words stay English (special, hesitate); short ones are Lao (than ທັນ)
                        string squeezed = System.Text.RegularExpressions.Regex.Replace(lower, "(.)\\1+", "$1");
                        bool stretchedHappy = squeezed == "hap" && lower != squeezed; // "happpp", not "hap" (ຮັບ)
                        double own = KeepAsTyped.Contains(lower) || KeepAsTyped.Contains(squeezed) || stretchedHappy || english ? 5 : -0.6 * piece.Length;
                        // Tech words people leave in English (internet, online, file): their Lao spelling (ອິນເຕີເນັດ) mustn't win.
                        if (KeepAsTyped.Contains(lower) && piece.Length >= 4 && !isKnown) own = 9;
                        // So do long common English words (application, important): chopped into Lao sounds they become
                        // made-up words (ອາຟຼິ + ຈະ + ຕອນ) that a common pair after them ("ຕອນ ນີ້") could otherwise carry.
                        if (english && piece.Length >= 7) own = 9;
                        // An English word followed by another English word ("vibe code"): English from the start, so this
                        // reading is still around when the next word arrives (see below).
                        if (own < 5 && Englishish(lower) && Englishish(NextTypedWord(s, b, spaceBefore))) own = 5;
                        // A chat word with a Lao reading (ok ໂອເຄ, ya ຢາ) inside a Lao sentence: the Lao can win ("ok br" ໂອເຄບໍ່).
                        if (own == 5 && !english && allWords > 1 && isKnown && piece.Length <= 3) own = 3.0;
                        var from = best[a][0];
                        Offer(best[b], new Step { Score = from.Score + own, From = from, Start = a, End = b, Word = null });
                        // Right after an English word you kept, an English word stays English too: "vibe code" is two English
                        // words, not ວິພາ + code. More so when English often puts them together.
                        if (Englishish(lower))
                            foreach (var p in best[a])
                            {
                                if (p.Word != null || p.From == null) continue;
                                string prevTyped = s.Substring(p.Start, p.End - p.Start).ToLowerInvariant();
                                if (!Englishish(prevTyped)) continue;
                                double pairBonus = 4.0 + (lex.Follows(prevTyped, lower) > 0 ? 1.0 : 0);
                                Offer(best[b], new Step { Score = p.Score + Math.Max(own, 5) + pairBonus, From = p, Start = a, End = b, Word = null });
                            }
                    }
                }
            }
            if (best[n].Count == 0) return phrase;
            if (Explain != null)
                foreach (var top in best[n].Take(5))
                {
                    var words = new List<string>();
                    for (var st = top; st.From != null; st = st.From) words.Insert(0, (st.Word ?? s.Substring(st.Start, st.End - st.Start)) + "(" + (st.Score - st.From.Score).ToString("0.0") + ")");
                    Explain.Add(top.Score.ToString("0.00") + "  " + string.Join(" + ", words));
                }

            Func<Step, List<Step>> chain = last =>
            {
                var list = new List<Step>();
                for (var st = last; st.From != null; st = st.From) list.Add(st);
                list.Reverse();
                return list;
            };
            var path = chain(best[n][0]);
            foreach (var st in path)
                // Typed words this piece covers (a piece can span "sa bai" or sit inside "khobjai").
                if (st.Word != null && st.Matched) matched += Math.Max(1, Enumerable.Range(st.Start, st.End - st.Start).Count(x => spaceBefore[x]));
            matched = Math.Min(matched, tokens);

            // The runner-up: the word on the path with the closest other reading of the same letters.
            for (int p = 0; p < path.Count; p++)
                foreach (var other in best[path[p].End])
                {
                    if (other.Start != path[p].Start || other.Word == null || other.Word == path[p].Word || !other.Matched) continue;
                    double gap = path[p].Score - other.Score;
                    if (gap >= margin) continue;
                    margin = gap;
                    alternative = Render(phrase, s, chain(other).Concat(path.Skip(p + 1)).ToList(), boundary, spaceBefore);
                }
            Func<List<Step>, List<KeyValuePair<string, string>>> pairsOf = steps =>
                steps.Select(st => new KeyValuePair<string, string>(s.Substring(st.Start, st.End - st.Start), st.Word)).ToList();
            phrasePairs = pairsOf(path);
            phraseAltPairs = null;
            if (alternative != null)
                for (int p = 0; p < path.Count; p++)
                    foreach (var other in best[path[p].End])
                        if (other.Start == path[p].Start && other.Word != null && other.Word != path[p].Word && other.Matched && path[p].Score - other.Score == margin)
                            phraseAltPairs = pairsOf(chain(other).Concat(path.Skip(p + 1)).ToList());
            return Render(phrase, s, path, boundary, spaceBefore);
        }

        string Render(string phrase, string s, List<Step> path, Func<int, bool> boundary, List<bool> spaceBefore)
        {
            var words = new List<string>();
            foreach (var st in path)
            {
                string typed = s.Substring(st.Start, st.End - st.Start);
                // A capitalized word is a name ("Yoh hyu" → ໂຢ ເຮັດຫຍັງຢູ່): Lao puts spaces around names. At the start of
                // the text a capital may just start the sentence, so there only for a word that isn't a common one.
                bool oneWord = boundary(st.Start) && boundary(st.End) && !Enumerable.Range(st.Start + 1, st.End - st.Start - 1).Any(x => spaceBefore[x]);
                bool name = st.Word != null && oneWord && char.IsUpper(typed[0]) && !IsKnown(typed.ToLowerInvariant())
                            && (st.Start > 0 || !ChatWords.Contains(st.Word));
                words.Add(st.Word == null ? " " + typed + " " : name ? " " + st.Word + " " : st.Word);
            }
            // Lao repeats a word with ໆ: ຫຼາຍ ຫຼາຍ → ຫຼາຍໆ.
            var sb = new StringBuilder();
            for (int w = 0; w < words.Count; w++)
            {
                if (w > 0 && words[w] == words[w - 1] && !words[w].StartsWith(" ")) { if (!sb.ToString().EndsWith("ໆ")) sb.Append('ໆ'); continue; }
                // Lao has no spaces between words, but puts one around ແລະ (and) and before a new clause (ແຕ່, ເພາະ).
                if (words[w] == "ແລະ") sb.Append(" ແລະ ");
                else if (w > 0 && (words[w] == "ແຕ່" || words[w] == "ເພາະ")) sb.Append(" " + words[w]);
                else sb.Append(words[w]);
            }
            string result = sb.ToString().Replace("  ", " ").Trim();
            // Keep the spaces the user had at the ends of the phrase.
            if (phrase.StartsWith(" ")) result = " " + result;
            if (phrase.EndsWith(" ")) result += " ";
            return result;
        }
    }
}