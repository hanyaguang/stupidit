"""Django 5.0 copies template contexts with copy(super()), which fails on Python 3.14."""


def apply():
    import django
    from django.template.context import BaseContext

    if django.VERSION >= (5, 1):
        return

    def __copy__(self):
        duplicate = self.__class__.__new__(self.__class__)
        duplicate.__dict__.update(self.__dict__)
        duplicate.dicts = self.dicts[:]
        return duplicate

    BaseContext.__copy__ = __copy__


apply()
