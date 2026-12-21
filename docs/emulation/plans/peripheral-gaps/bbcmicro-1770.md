# Zgodność WD1770 BBC

## Stan

Zatrzask Acorn pod FE80 wybiera napęd, stronę i gęstość. Bit 5 zwalnia reset. Rejestry kontrolera znajdują się pod FE84–FE87. Przerwania i DRQ wywołują NMI.

## Weryfikacja

Testy BBC sprawdzają wybór napędu, FM i MFM, odczyt i zapis sektora, potwierdzenie przerwania oraz reset zatrzaskiem. Test CPU sprawdza odbiór sektora przez NMI. Szczegóły rozruchu DFS i ADFS wymagają zgodnego ROM-u i obrazu dysku.

## Źródła

- [b-em — kontroler WD1770](https://github.com/stardot/b-em/blob/master/src/wd1770.c)
- [Instrukcja Acorn](https://chrisacorns.computinghistory.org.uk/docs/Acorn/Manuals/Acorn_BBCSMOct85_Sec2.pdf)
