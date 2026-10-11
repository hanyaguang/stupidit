import re

from rest_framework import serializers

from api import models


def strip_text(attrs, names):
    for name in names:
        value = attrs.get(name)
        if isinstance(value, str):
            attrs[name] = value.strip()
    return attrs


def org_label(company):
    name = company.firm.name if company.firm_id and company.firm else company.companyname
    return f"{name} / {company.companyoffice} / {company.companydepartment}"


FIRM_CODE = re.compile(r"^[A-Z0-9][A-Z0-9-]{1,31}$")


class FirmSerializer(serializers.ModelSerializer):
    class Meta:
        model = models.firm
        fields = ["id", "name", "code"]
        extra_kwargs = {
            "name": {"error_messages": {"required": "请填写公司名称", "blank": "请填写公司名称"}},
            "code": {"error_messages": {"required": "请填写公司代码", "blank": "请填写公司代码"}},
        }

    def validate_name(self, value):
        value = value.strip()
        if not value:
            raise serializers.ValidationError("请填写公司名称")
        return value

    def validate_code(self, value):
        code = value.strip().upper()
        if not FIRM_CODE.fullmatch(code):
            raise serializers.ValidationError("公司代码用 2 到 32 位大写字母、数字或连字符，并以字母或数字开头")
        taken = models.firm.objects.filter(code__iexact=code)
        if self.instance is not None:
            taken = taken.exclude(pk=self.instance.pk)
        if taken.exists():
            raise serializers.ValidationError("公司代码已存在")
        return code


class CompanySerializer(serializers.ModelSerializer):
    firm_name = serializers.SerializerMethodField()
    firm_code = serializers.SerializerMethodField()

    class Meta:
        model = models.company
        fields = ["id", "firm", "firm_name", "firm_code", "companyname", "companyoffice", "companydepartment"]
        extra_kwargs = {
            "firm": {"required": True, "allow_null": False, "error_messages": {"required": "请选择公司", "null": "请选择公司"}},
            "companyname": {"read_only": True},
            "companyoffice": {"error_messages": {"required": "请填写办公室", "blank": "请填写办公室"}},
            "companydepartment": {"error_messages": {"required": "请填写部门", "blank": "请填写部门"}},
        }

    def get_firm_name(self, obj):
        return obj.firm.name if obj.firm_id and obj.firm else obj.companyname

    def get_firm_code(self, obj):
        return obj.firm.code if obj.firm_id and obj.firm else ""

    def validate(self, attrs):
        attrs = strip_text(attrs, ["companyoffice", "companydepartment"])
        for name, label in (("companyoffice", "办公室"), ("companydepartment", "部门")):
            if name in attrs and not attrs[name]:
                raise serializers.ValidationError({name: f"请填写{label}"})
        firm = attrs.get("firm", getattr(self.instance, "firm", None))
        if firm is None:
            raise serializers.ValidationError({"firm": "请选择公司"})
        attrs["companyname"] = firm.name
        return attrs


class EmployeeSerializer(serializers.ModelSerializer):
    offices = serializers.SerializerMethodField()
    departments = serializers.SerializerMethodField()

    class Meta:
        model = models.employee
        fields = [
            "id",
            "username",
            "onboarddate",
            "offboarddate",
            "companyoffice",
            "companydepartment",
            "offices",
            "departments",
        ]
        extra_kwargs = {
            "username": {"error_messages": {"required": "请填写用户姓名", "blank": "请填写用户姓名"}},
            "onboarddate": {"error_messages": {"required": "请填写入职日期", "invalid": "入职日期格式不正确"}},
            "offboarddate": {"required": False, "allow_null": True, "error_messages": {"invalid": "离职日期格式不正确"}},
        }

    def get_offices(self, obj):
        return [org_label(item) for item in obj.companyoffice.all()]

    def get_departments(self, obj):
        return [org_label(item) for item in obj.companydepartment.all()]

    def validate(self, attrs):
        attrs = strip_text(attrs, ["username"])
        if "username" in attrs and not attrs["username"]:
            raise serializers.ValidationError({"username": "请填写用户姓名"})
        onboard = attrs.get("onboarddate", getattr(self.instance, "onboarddate", None))
        if "offboarddate" in attrs:
            offboard = attrs["offboarddate"]
        else:
            offboard = getattr(self.instance, "offboarddate", None)
        if offboard and onboard and offboard < onboard:
            raise serializers.ValidationError({"offboarddate": "离职日期不能早于入职日期"})
        return attrs


class ComputersSerializer(serializers.ModelSerializer):
    owner_name = serializers.SerializerMethodField()
    firm_name = serializers.SerializerMethodField()
    firm_code = serializers.SerializerMethodField()
    online = serializers.SerializerMethodField()
    remote_ready = serializers.SerializerMethodField()
    last_seen = serializers.DateTimeField(read_only=True)

    class Meta:
        model = models.computers
        fields = [
            "id",
            "hostname",
            "ip",
            "computerusernames",
            "username",
            "owner_name",
            "firm",
            "firm_name",
            "firm_code",
            "cpu",
            "ram",
            "graphiccard",
            "motherboard",
            "model",
            "sn",
            "purchasedate",
            "scrapdate",
            "remark",
            "online",
            "remote_ready",
            "last_seen",
        ]
        extra_kwargs = {
            "hostname": {"error_messages": {"required": "请填写计算机名", "blank": "请填写计算机名"}},
            "ip": {"error_messages": {"required": "请填写 IP", "blank": "请填写 IP"}},
            "computerusernames": {"error_messages": {"required": "请填写系统用户名", "blank": "请填写系统用户名"}},
            "cpu": {"error_messages": {"required": "请填写 CPU", "blank": "请填写 CPU"}},
            "ram": {"error_messages": {"required": "请填写内存", "blank": "请填写内存"}},
            "graphiccard": {"error_messages": {"required": "请填写显卡", "blank": "请填写显卡"}},
            "motherboard": {"error_messages": {"required": "请填写主板", "blank": "请填写主板"}},
            "model": {"error_messages": {"required": "请填写型号", "blank": "请填写型号"}},
            "purchasedate": {
                "required": True,
                "allow_null": False,
                "error_messages": {
                    "required": "请填写购买日期",
                    "null": "请填写购买日期",
                    "invalid": "购买日期格式不正确",
                },
            },
            "scrapdate": {"required": False, "allow_null": True, "error_messages": {"invalid": "报废日期格式不正确"}},
            "sn": {"error_messages": {"blank": "请填写 SN"}},
            "username": {"allow_null": True, "required": False},
            "firm": {
                "required": True,
                "allow_null": False,
                "error_messages": {"required": "请选择所属公司", "null": "请选择所属公司"},
            },
        }

    def get_owner_name(self, obj):
        if obj.username_id and obj.username:
            return obj.username.username
        return ""

    def get_firm_name(self, obj):
        return obj.firm.name if obj.firm_id and obj.firm else ""

    def get_firm_code(self, obj):
        return obj.firm.code if obj.firm_id and obj.firm else ""

    def get_online(self, obj):
        return obj.presence()

    def get_remote_ready(self, obj):
        return obj.remote_ready()

    def validate(self, attrs):
        attrs = strip_text(attrs, [
            "hostname", "ip", "computerusernames", "cpu", "ram", "graphiccard", "motherboard", "model", "sn", "remark",
        ])
        labels = {
            "hostname": "计算机名",
            "ip": "IP",
            "computerusernames": "系统用户名",
            "cpu": "CPU",
            "ram": "内存",
            "graphiccard": "显卡",
            "motherboard": "主板",
            "model": "型号",
            "sn": "SN",
        }
        errors = {name: f"请填写{label}" for name, label in labels.items() if name in attrs and not attrs[name]}
        if self.instance is None and "sn" not in attrs:
            errors["sn"] = "请填写 SN"
        if errors:
            raise serializers.ValidationError(errors)
        purchase = attrs.get("purchasedate", getattr(self.instance, "purchasedate", None))
        if "scrapdate" in attrs:
            scrap = attrs["scrapdate"]
        else:
            scrap = getattr(self.instance, "scrapdate", None)
        if scrap and purchase and scrap < purchase:
            raise serializers.ValidationError({"scrapdate": "报废日期不能早于购买日期"})
        return attrs


class AssignmentSerializer(serializers.ModelSerializer):
    computers = serializers.SerializerMethodField()
    employees = serializers.SerializerMethodField()

    class Meta:
        model = models.userTocomputer
        fields = ["id", "hostname", "username", "assigndate", "unassighdate", "computers", "employees"]
        extra_kwargs = {
            "assigndate": {"error_messages": {"required": "请填写分配日期", "invalid": "分配日期格式不正确"}},
            "unassighdate": {"required": False, "allow_null": True, "error_messages": {"invalid": "交回日期格式不正确"}},
            "hostname": {
                "allow_empty": False,
                "error_messages": {"empty": "请至少选择一台电脑", "required": "请至少选择一台电脑"},
            },
            "username": {
                "allow_empty": False,
                "error_messages": {"empty": "请至少选择一名员工", "required": "请至少选择一名员工"},
            },
        }

    def get_computers(self, obj):
        return [{"id": item.id, "hostname": item.hostname, "ip": item.ip} for item in obj.hostname.all()]

    def get_employees(self, obj):
        return [{"id": item.id, "username": item.username} for item in obj.username.all()]

    def validate(self, attrs):
        hostnames = attrs.get("hostname", None)
        usernames = attrs.get("username", None)
        if self.instance is None:
            if not hostnames:
                raise serializers.ValidationError({"hostname": "请至少选择一台电脑"})
            if not usernames:
                raise serializers.ValidationError({"username": "请至少选择一名员工"})
        else:
            if hostnames is not None and len(hostnames) == 0:
                raise serializers.ValidationError({"hostname": "请至少选择一台电脑"})
            if usernames is not None and len(usernames) == 0:
                raise serializers.ValidationError({"username": "请至少选择一名员工"})

        assign = attrs.get("assigndate", getattr(self.instance, "assigndate", None))
        if "unassighdate" in attrs:
            returned = attrs["unassighdate"]
        else:
            returned = getattr(self.instance, "unassighdate", None)
        if returned and assign and returned < assign:
            raise serializers.ValidationError({"unassighdate": "交回日期不能早于分配日期"})
        return attrs
