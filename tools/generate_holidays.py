"""Generate the offline taskbar index with holidays==0.111 and Babel==2.19.0."""
from pathlib import Path
import gzip

from babel import Locale
import holidays

names = [Locale.parse(lang).territories for lang in ("zh_Hans", "en")]
rows = []
for code in sorted(holidays.list_supported_countries()):
    if len(code) != 2 or not code.isupper() or code == "UK":
        continue  # UK is an alias for GB.
    english = holidays.country_holidays(code, years=range(2025, 2032), language="en_US")
    local = holidays.country_holidays(code, years=range(2025, 2032), language="zh_CN") if code == "CN" else english
    for day, title in english.items():
        if 2025 <= day.year <= 2031:
            fields = [day.strftime("%Y%m%d"), *(locale.get(code, code) for locale in names), local[day], title]
            assert all("\t" not in field and "\n" not in field for field in fields)
            rows.append("\t".join(fields))

target = Path(__file__).resolve().parents[1] / "src/Glimbar/Data/PublicHolidays.tsv.gz"
target.parent.mkdir(exist_ok=True)
with target.open("wb") as output, gzip.GzipFile(filename="", fileobj=output, mode="wb", mtime=0) as archive:
    archive.write("\n".join(sorted(rows)).encode("utf-8"))
print(f"{len(rows)} public holidays")
