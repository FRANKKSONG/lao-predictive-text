namespace PredictiveText
{
    /// <summary>Common words so suggestions work on day one. Your own words outrank these quickly.</summary>
    internal static class SeedWords
    {
        public const string Thai = @"
สวัสดี ขอบคุณ ครับ ค่ะ ครับผม ไม่ ใช่ มี เป็น ได้ ไป มา ทำ ให้ จะ แล้ว ที่ และ หรือ แต่ เพราะ ว่า กับ ของ ใน จาก
ถึง เรา ฉัน ผม คุณ เขา เธอ พวก มัน นี้ นั้น อะไร ทำไม อย่างไร ยังไง ที่ไหน เมื่อไหร่ ใคร เท่าไหร่ วันนี้ พรุ่งนี้
เมื่อวาน ตอนนี้ เดี๋ยว ตอนเช้า ตอนเย็น กลางคืน สัปดาห์ เดือน เวลา ชั่วโมง นาที ทำงาน บ้าน โรงเรียน มหาวิทยาลัย
ร้าน อาหาร กิน ข้าว น้ำ กาแฟ อร่อย หิว อิ่ม นอน ตื่น เดิน วิ่ง ขับรถ เครื่องบิน เดินทาง เที่ยว ทะเล ภูเขา เมือง
ประเทศ ไทย ลาว ภาษา อังกฤษ เรียน สอน หนังสือ อ่าน เขียน พูด ฟัง ดู เห็น รู้ เข้าใจ คิด รัก ชอบ อยาก ต้องการ ต้อง
ควร อาจจะ คง จริง จริงๆ มาก น้อย เยอะ ทั้งหมด ทุก บาง หลาย ดี สวย ใหญ่ เล็ก ใหม่ เก่า ร้อน หนาว เย็น ง่าย ยาก เร็ว
ช้า สนุก เหนื่อย สบาย สบายดี ขอโทษ ไม่เป็นไร ยินดี ช่วย ช่วยเหลือ โทรศัพท์ โทร ข้อความ ส่ง รับ ซื้อ ขาย ราคา เงิน
บาท จ่าย แพง ถูก เพื่อน ครอบครัว พ่อ แม่ พี่ น้อง ลูก สามี ภรรยา แฟน คน ผู้ชาย ผู้หญิง เด็ก งาน ประชุม บริษัท
ลูกค้า โครงการ ปัญหา คำถาม คำตอบ ข้อมูล ระบบ คอมพิวเตอร์ อินเทอร์เน็ต เว็บไซต์ ไฟล์ รูป วิดีโอ เพลง หนัง เกม
กรุณา ขอ สามารถ เริ่ม จบ เสร็จ แก้ไข เปลี่ยน เปิด ปิด ใช้ ลอง ตรวจสอบ เรียบร้อย แน่นอน ประมาณ เกี่ยวกับ สำหรับ
ระหว่าง ก่อน หลัง ตั้งแต่ จนถึง เพื่อ ถ้า เมื่อ ขณะที่ อีก ยัง เคย กำลัง เลย ด้วย กรุงเทพ สุขภาพ โรงพยาบาล หมอ
ตลาด ห้าง ห้องน้ำ ห้อง ประตู หน้าต่าง โต๊ะ เก้าอี้ ความรัก ความสุข ความคิด ความรู้ ประสบการณ์ ธุรกิจ การศึกษา
รัฐบาล สังคม วัฒนธรรม ประวัติศาสตร์ ธรรมชาติ สิ่งแวดล้อม
";

        public const string Lao = @"
ສະບາຍດີ ຂອບໃຈ ຂອບໃຈຫຼາຍ ເຈົ້າ ຂ້ອຍ ພວກເຮົາ ລາວ ເຂົາ ທ່ານ ບໍ່ ແມ່ນ ມີ ເປັນ ໄດ້ ໄປ ມາ ເຮັດ ໃຫ້ ຈະ ແລ້ວ ກໍ່ ທີ່
ແລະ ຫຼື ແຕ່ ເພາະ ວ່າ ກັບ ຂອງ ໃນ ຈາກ ເຖິງ ນີ້ ນັ້ນ ຫຍັງ ເປັນຫຍັງ ແນວໃດ ຢູ່ໃສ ເມື່ອໃດ ໃຜ ເທົ່າໃດ ມື້ນີ້ ມື້ອື່ນ
ມື້ວານ ຕອນນີ້ ຕອນເຊົ້າ ຕອນແລງ ກາງຄືນ ອາທິດ ເດືອນ ເວລາ ຊົ່ວໂມງ ນາທີ ເຮັດວຽກ ວຽກ ບ້ານ ໂຮງຮຽນ ຮ້ານ ອາຫານ
ກິນ ເຂົ້າ ນ້ຳ ກາເຟ ແຊບ ຫິວ ອີ່ມ ນອນ ຕື່ນ ຍ່າງ ແລ່ນ ລົດ ເດີນທາງ ທ່ຽວ ເມືອງ ປະເທດ ພາສາ ຮຽນ ສອນ ປຶ້ມ ອ່ານ ຂຽນ
ເວົ້າ ຟັງ ເບິ່ງ ເຫັນ ຮູ້ ເຂົ້າໃຈ ຄິດ ຮັກ ມັກ ຢາກ ຕ້ອງການ ຕ້ອງ ຄວນ ອາດຈະ ແທ້ ແທ້ໆ ຫຼາຍ ໜ້ອຍ ທັງໝົດ ທຸກ ບາງ
ດີ ງາມ ໃຫຍ່ ນ້ອຍ ໃໝ່ ເກົ່າ ຮ້ອນ ໜາວ ເຢັນ ງ່າຍ ຍາກ ໄວ ຊ້າ ມ່ວນ ເມື່ອຍ ສະບາຍ ຂໍໂທດ ບໍ່ເປັນຫຍັງ ຍິນດີ ຊ່ວຍ
ໂທລະສັບ ໂທ ຂໍ້ຄວາມ ສົ່ງ ຮັບ ຊື້ ຂາຍ ລາຄາ ເງິນ ກີບ ຈ່າຍ ແພງ ຖືກ ໝູ່ ຄອບຄົວ ພໍ່ ແມ່ ອ້າຍ ເອື້ອຍ ນ້ອງ ລູກ ຜົວ
ເມຍ ແຟນ ຄົນ ຜູ້ຊາຍ ຜູ້ຍິງ ເດັກນ້ອຍ ກອງປະຊຸມ ບໍລິສັດ ບັນຫາ ຄຳຖາມ ຄຳຕອບ ຂໍ້ມູນ ຄອມພິວເຕີ ອິນເຕີເນັດ ຮູບ
ວິດີໂອ ເພງ ກະລຸນາ ຂໍ ສາມາດ ເລີ່ມ ສຳເລັດ ແກ້ໄຂ ປ່ຽນ ເປີດ ປິດ ໃຊ້ ລອງ ແນ່ນອນ ປະມານ ກ່ຽວກັບ ສຳລັບ ລະຫວ່າງ
ກ່ອນ ຫຼັງ ຕັ້ງແຕ່ ເພື່ອ ຖ້າ ເມື່ອ ອີກ ຍັງ ເຄີຍ ກຳລັງ ເລີຍ ວຽງຈັນ ສຸຂະພາບ ໂຮງໝໍ ທ່ານໝໍ ຢາ ຕະຫຼາດ ຫ້ອງນ້ຳ
ຫ້ອງ ປະຕູ ປ່ອງຢ້ຽມ ໂຕະ ຕັ່ງ ຄວາມຮັກ ຄວາມສຸກ ຄວາມຄິດ ທຸລະກິດ ການສຶກສາ ລັດຖະບານ ສັງຄົມ ວັດທະນະທຳ ທຳມະຊາດ
";

        public const string English = @"
the and that have for not with you this but his from they say her she will one all would there their what
out about who get which when make can like time just him know take people into year your good some could
them see other than then now look only come its over think also back after use two how our work first well
way even new want because any these give day most thanks thank please sorry okay yes yeah maybe probably
actually really something anything everything nothing someone anyone everyone tomorrow today tonight yesterday
morning afternoon evening night week weekend month later soon already always never sometimes usually again
still though although however because before after during while until since through between without within
around against among across along behind beyond above below under again where why how what which whose
should would could might must shall can will need want going doing having being getting making taking coming
looking thinking working trying saying telling asking playing watching reading writing talking waiting
about above after again against almost alone along already also although always another answer anyway
appreciate available away awesome basically beautiful become began begin believe best better big birthday
book both bring brother busy buy call came cannot car care careful case cause certain chance change check
child children city class clean clear close code computer cool course create current cut dad dear decide
definitely different difficult dinner done door down download drive during each early easy eat else email
end enough even ever every exactly example excited expect experience explain family far fast feel few file
find fine finish fix follow food found free friend friends fun funny game gave great group guess guys hand
happen happy hard head hear help here high hold home hope hour house idea important information inside
instead interesting issue job keep kind last late learn least leave left less let life light line link
list little live long lose lot love lunch made mail main man many matter mean meeting message mind minute
money more mother move much music name near need next nice number office often once open order own page
part party pass past pay phone picture place plan play point possible post pretty problem program project
question quick quite ready reason remember reply right room run same school second send sent set share
short show side simple since sister small sound speak start stay stop story study stuff sure system talk
team tell thing things those thought together told took top try turn under understand update upon video
wait walk watch water what whatever where whether while white whole wish without woman wonder word world
worry write wrong yet young yourself
";
    }
}
